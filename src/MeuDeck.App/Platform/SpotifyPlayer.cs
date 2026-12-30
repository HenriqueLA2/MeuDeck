using System.Runtime.InteropServices;
using MeuDeck.Core.Config;
using MeuDeck.Core.Spotify;
using Microsoft.Extensions.Logging;
using Windows.Media.Control;

namespace MeuDeck.App.Platform;

/// <summary>
/// Controla o Spotify pela API de sessões de mídia do Windows, a mesma do painel de volume. Cada app
/// que toca algo tem a própria sessão, e aqui só a do Spotify é usada: nunca a "sessão atual", que
/// poderia ser um vídeo no navegador.
/// </summary>
internal sealed class SpotifyPlayer : ISpotifyPlayer, IDisposable
{
    // Uma troca de música gera uma rajada de avisos; lê tudo uma vez, quando ela termina.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan RetryTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(3);

    /// <summary>O player acabou de abrir e ainda não contou ao Windows o que está tocando.</summary>
    private const int NotReady = unchecked((int)0x80070015);
    private static readonly TimeSpan NotReadyTime = TimeSpan.FromMilliseconds(300);

    private readonly ILogger _logger;
    private readonly SpotifyArtwork _artwork = new();
    private readonly SemaphoreSlim _reading = new(1, 1);
    private readonly System.Threading.Timer _settle;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string? _lastProblem;
    private volatile bool _disposed;

    public SpotifyPlayer(ILoggerFactory loggers)
    {
        _logger = loggers.CreateLogger<SpotifyPlayer>();
        _settle = new System.Threading.Timer(_ => _ = RefreshAsync());
        ReadAfter(TimeSpan.Zero);
    }

    public SpotifyState State { get; private set; } = SpotifyState.Closed;

    public string Details { get; private set; } = "ainda não conferido";

    public event Action? StateChanged;

    public async Task<bool> SendAsync(SpotifyCommand command, CancellationToken cancellation)
    {
        if (_session is not { } session) return false;

        var request = command switch
        {
            SpotifyCommand.Next => session.TrySkipNextAsync(),
            SpotifyCommand.Previous => session.TrySkipPreviousAsync(),
            _ => session.TryTogglePlayPauseAsync(),
        };
        var accepted = await request.AsTask(cancellation);
        ReadAfter(SettleTime);
        return accepted;
    }

    public void Dispose()
    {
        _disposed = true;
        _settle.Dispose();
        Disconnect();
    }

    /// <summary>
    /// O app instalado pelo site se identifica como "Spotify.exe"; o da Microsoft Store, como
    /// "SpotifyAB.SpotifyMusic_...!Spotify". Navegadores usam o nome deles, mesmo tocando o Spotify.
    /// </summary>
    private static bool IsSpotify(GlobalSystemMediaTransportControlsSession session) =>
        session.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase);

    private async Task RefreshAsync()
    {
        if (!await _reading.WaitAsync(0))
        {
            ReadAfter(SettleTime);
            return;
        }
        try
        {
            await ReadAsync();
            _lastProblem = null;
        }
        catch (COMException ex) when (ex.HResult == NotReady)
        {
            ReadAfter(NotReadyTime);
        }
        catch (Exception ex)
        {
            // Topo de um temporizador: uma exceção aqui derrubaria o app. O serviço de mídia pode
            // estar reiniciando, ou o Spotify pode ter fechado no meio da leitura.
            if (_lastProblem != ex.Message) _logger.LogWarning(ex, "Não foi possível ler a mídia do Windows.");
            _lastProblem = ex.Message;
            Details = $"falha ao ler a mídia do Windows ({ex.Message.Trim()})";
            Disconnect(); // na próxima tentativa, começa de novo com o serviço
            Publish(SpotifyState.Closed);
            ReadAfter(RetryTime);
        }
        finally
        {
            _reading.Release();
        }
    }

    private async Task ReadAsync()
    {
        if (_manager is null)
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += OnSessionsChanged;
        }

        var sessions = _manager.GetSessions();
        var spotify = sessions.Where(IsSpotify).ToList();
        Attach(spotify.FirstOrDefault(IsPlaying) ?? spotify.FirstOrDefault());
        var details = "apps com mídia: " + string.Join(", ", sessions.Select(s => s.SourceAppUserModelId).DefaultIfEmpty("nenhum"));
        if (details != Details) _logger.LogInformation("Leitura da mídia do Windows; {Detalhes}.", details);
        Details = details;

        Publish(_session is null ? SpotifyState.Closed : await DescribeAsync(_session));
    }

    private async Task<SpotifyState> DescribeAsync(GlobalSystemMediaTransportControlsSession session)
    {
        var controls = session.GetPlaybackInfo().Controls;
        var media = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(ReadTimeout);
        var cover = media?.Thumbnail is { } thumbnail ? await _artwork.ReadAsync(thumbnail).WaitAsync(ReadTimeout) : null;
        return new SpotifyState(
            IsOpen: true, IsPlaying(session), controls.IsNextEnabled, controls.IsPreviousEnabled,
            media?.Title ?? "", media?.Artist ?? "", cover);
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session) =>
        session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(session, _session)) return;
        var previous = _session;
        _session = session;
        if (previous is not null)
        {
            WinApi.Try(() => previous.PlaybackInfoChanged -= OnPlaybackChanged);
            WinApi.Try(() => previous.MediaPropertiesChanged -= OnMediaChanged);
        }
        if (session is not null)
        {
            session.PlaybackInfoChanged += OnPlaybackChanged;
            session.MediaPropertiesChanged += OnMediaChanged;
        }
    }

    private void Disconnect()
    {
        Attach(null);
        if (_manager is { } manager) WinApi.Try(() => manager.SessionsChanged -= OnSessionsChanged);
        _manager = null;
    }

    private void Publish(SpotifyState state)
    {
        if (state == State) return;
        if (state.IsOpen != State.IsOpen) _logger.LogInformation("Spotify {Situacao}.", state.IsOpen ? "encontrado" : "não encontrado");
        State = state;
        StateChanged?.Invoke();
    }

    private void ReadAfter(TimeSpan delay)
    {
        if (_disposed) return;
        try
        {
            _settle.Change(delay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Um último aviso do Windows chegou enquanto o app fechava.
        }
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) =>
        ReadAfter(SettleTime);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        ReadAfter(SettleTime);

    private void OnMediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        ReadAfter(SettleTime);
}
