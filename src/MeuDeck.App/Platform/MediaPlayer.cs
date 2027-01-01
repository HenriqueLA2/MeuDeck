using System.Runtime.InteropServices;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Config;
using MeuDeck.Core.Media;
using Microsoft.Extensions.Logging;
using Windows.Media.Control;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.SystemServices;

namespace MeuDeck.App.Platform;

/// <summary>
/// Controla o que toca pela API de sessões de mídia do Windows, a mesma do painel de volume. Cada app que toca algo
/// tem a própria sessão, e a escolha de uma delas é sempre deste programa: nunca a "sessão atual", que poderia ser a
/// de um vídeo no meio de uma música.
/// </summary>
internal sealed class MediaPlayer : IMediaPlayer, IDisposable
{
    // Uma troca de música gera uma rajada de avisos; lê tudo uma vez, quando ela termina.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan RetryTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Entre um vídeo e outro, o navegador some do Windows por um instante. As teclas não precisam piscar por isso.</summary>
    private static readonly TimeSpan GapTime = TimeSpan.FromSeconds(2);

    /// <summary>Quanto antes do fim soltar o vídeo: perto o bastante para acabar logo, sem passar do ponto.</summary>
    private static readonly TimeSpan EndMargin = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan OpeningPatience = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan OpeningStep = TimeSpan.FromMilliseconds(500);
    /// <summary>Entre um play e outro, dá tempo de o Spotify obedecer: dois seguidos tocariam e pausariam.</summary>
    private static readonly TimeSpan PlayInterval = TimeSpan.FromSeconds(3);

    /// <summary>O player acabou de abrir e ainda não contou ao Windows o que está tocando.</summary>
    private const int NotReady = unchecked((int)0x80070015);
    private static readonly TimeSpan NotReadyTime = TimeSpan.FromMilliseconds(300);

    private readonly DesktopApps _desktop;
    private readonly ILogger _logger;
    private readonly MediaArtwork _artwork = new();
    private readonly SemaphoreSlim _reading = new(1, 1);
    private readonly System.Threading.Timer _settle;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaMode _mode;
    /// <summary>Código do último programa controlado neste modo.</summary>
    private string? _app;
    private int _isOpening;
    /// <summary>De que modo é <see cref="State"/>, que demora um pouco mais para mudar.</summary>
    private MediaMode _stateMode;
    private long? _goneAt;
    private string? _lastProblem;
    private volatile bool _disposed;

    public MediaPlayer(DesktopApps desktop, ILoggerFactory loggers)
    {
        (_desktop, _logger) = (desktop, loggers.CreateLogger<MediaPlayer>());
        _settle = new System.Threading.Timer(_ => _ = RefreshAsync());
        ReadAfter(TimeSpan.Zero);
    }

    public MediaMode Mode
    {
        get => _mode;
        set
        {
            if (value == _mode) return;
            _mode = value;
            _app = null;
            Attach(null); // até a leitura terminar, um toque não pode ir para o programa do outro modo
            ReadAfter(TimeSpan.Zero);
        }
    }

    public MediaState State { get; private set; } = MediaState.Closed;

    public string Details { get; private set; } = "ainda não conferido";

    public event Action? StateChanged;

    public async Task<bool> SendAsync(MediaCommand command, CancellationToken cancellation)
    {
        if (_session is not { } session) return false;

        var controls = session.GetPlaybackInfo().Controls;
        var request = command switch
        {
            MediaCommand.PlayPause => session.TryTogglePlayPauseAsync(),
            MediaCommand.Next when controls.IsNextEnabled => session.TrySkipNextAsync(),
            MediaCommand.Previous when controls.IsPreviousEnabled => session.TrySkipPreviousAsync(),
            // O YouTube não oferece "próxima" nem "anterior" ao Windows, só a posição do vídeo. No fim, o próprio site
            // passa para o seguinte da lista ou da reprodução automática.
            MediaCommand.Next => session.TryChangePlaybackPositionAsync((session.GetTimelineProperties().EndTime - EndMargin).Ticks),
            _ => session.TryChangePlaybackPositionAsync(session.GetTimelineProperties().StartTime.Ticks),
        };
        var accepted = await request.AsTask(cancellation);
        // Pausado, o vídeo ficaria parado no último segundo.
        if (accepted && command == MediaCommand.Next && !controls.IsNextEnabled && !IsPlaying(session))
            await session.TryPlayAsync().AsTask(cancellation);
        ReadAfter(SettleTime);
        return accepted;
    }

    public async Task<bool> SetVolumeAsync(int volume, CancellationToken cancellation)
    {
        if (_app is not { } app) return false;
        var wasChanged = false;
        await Task.Run(() => WinApi.Try(() => wasChanged = AppVolume.Set(app, volume)), cancellation);
        if (wasChanged) Publish(State with { Volume = volume });
        return wasChanged;
    }

    public void Refresh()
    {
        if (!State.IsOpen || _app is not { } app) return;
        var volume = default(int?);
        if (WinApi.Try(() => volume = AppVolume.Read(app)) && State.IsOpen) Publish(State with { Volume = volume });
    }

    public async Task<bool> OpenSpotifyAsync(CancellationToken cancellation)
    {
        if (Volatile.Read(ref _isOpening) == 1) return true;
        if (FindSpotifyWindow() is null)
        {
            if (await _desktop.FindInstalledAsync(app => IsSpotify(app.Identity.UserModelId, app.Identity.Executable)) is not { } spotify) return false;
            var opening = await _desktop.OpenAsync(new AllowedApp("spotify", spotify.Name, spotify.Target), cancellation);
            if (opening is AppOpening.NotFound or AppOpening.Cancelled or AppOpening.Failed) return false;
        }
        _ = PlayWhenReadyAsync();
        return true;
    }

    public void Dispose()
    {
        _disposed = true;
        _settle.Dispose();
        Disconnect();
    }

    /// <summary>
    /// Até tocar a primeira música, o Spotify não se apresenta ao Windows como um player. O primeiro play vai direto
    /// para a janela dele, como o de um teclado com teclas de mídia; os seguintes, pela sessão.
    /// </summary>
    private async Task PlayWhenReadyAsync()
    {
        if (Interlocked.Exchange(ref _isOpening, 1) == 1) return;
        try
        {
            if (!State.IsOpen) Publish(MediaState.Closed with { IsOpening = true });
            var deadline = Environment.TickCount64 + (long)OpeningPatience.TotalMilliseconds;
            var next = 0L;
            while (Environment.TickCount64 < deadline)
            {
                await Task.Delay(OpeningStep);
                if (_disposed || _mode != MediaMode.Spotify || State is { IsOpen: true, IsPlaying: true }) return;
                if (Environment.TickCount64 < next) continue;
                if (_session is { } session) await session.TryPlayAsync();
                else if (FindSpotifyWindow() is { } window) PressPlayOn(window);
                else continue;
                next = Environment.TickCount64 + (long)PlayInterval.TotalMilliseconds;
            }
            _logger.LogInformation("O Spotify abriu, mas não começou a tocar.");
        }
        catch (Exception ex)
        {
            // Ninguém espera por esta tarefa. O Spotify pode ter fechado no meio.
            _logger.LogWarning(ex, "Não foi possível dar o play ao abrir o Spotify.");
        }
        finally
        {
            Volatile.Write(ref _isOpening, 0);
            ReadAfter(TimeSpan.Zero);
        }
    }

    /// <summary>O mesmo aviso que o Windows manda à janela da frente quando alguém usa a tecla de mídia do teclado.</summary>
    private static void PressPlayOn(HWND window) => PInvoke.PostMessage(
        window, PInvoke.WM_APPCOMMAND, (nuint)(nint)window, (int)APPCOMMAND_ID.APPCOMMAND_MEDIA_PLAY_PAUSE << 16);

    private static HWND? FindSpotifyWindow()
    {
        foreach (var window in OpenWindows.Read())
        {
            if (IsSpotify(window.Owner.UserModelId, window.Owner.Executable)) return window.Handle;
        }
        return null;
    }

    private static bool IsSpotify(string? userModelId, string? executable) =>
        Path.GetFileName(executable)?.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase) == true
        || (executable is null && userModelId is not null && MediaSessions.IsSpotify(userModelId));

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
            // estar reiniciando, ou o player pode ter fechado no meio da leitura.
            if (_lastProblem != ex.Message) _logger.LogWarning(ex, "Não foi possível ler a mídia do Windows.");
            _lastProblem = ex.Message;
            Details = $"falha ao ler a mídia do Windows ({ex.Message.Trim()})";
            Disconnect(); // na próxima tentativa, começa de novo com o serviço
            Publish(MediaState.Closed);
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
            _manager.CurrentSessionChanged += OnCurrentChanged; // outro navegador começou a tocar
        }

        var mode = _mode;
        var sessions = _manager.GetSessions();
        var current = _manager.GetCurrentSession()?.SourceAppUserModelId;
        List<MediaSession> found =
            [.. sessions.Select(session => new MediaSession(session.SourceAppUserModelId, IsPlaying(session), session.SourceAppUserModelId == current))];
        var chosen = MediaSessions.Choose(mode, found, _app) is { } index ? sessions[index] : null;
        Attach(chosen);
        _app = chosen?.SourceAppUserModelId ?? _app;
        var details = "apps com mídia: " + string.Join(", ", found.Select(session => session.App).DefaultIfEmpty("nenhum"));
        if (details != Details) _logger.LogInformation("Leitura da mídia do Windows; {Detalhes}.", details);
        Details = details;

        if (chosen is null && State.IsOpen && _stateMode == mode)
        {
            _goneAt ??= Environment.TickCount64;
            var left = _goneAt.Value + (long)GapTime.TotalMilliseconds - Environment.TickCount64;
            if (left > 0)
            {
                ReadAfter(TimeSpan.FromMilliseconds(left));
                return;
            }
        }
        _goneAt = null;
        var state = chosen is null
            ? MediaState.Closed with { IsOpening = mode == MediaMode.Spotify && Volatile.Read(ref _isOpening) == 1 }
            : await DescribeAsync(chosen, mode);
        if (mode != _mode) return; // o modo mudou no meio, e outra leitura já vem
        _stateMode = mode;
        Publish(state);
    }

    private async Task<MediaState> DescribeAsync(GlobalSystemMediaTransportControlsSession session, MediaMode mode)
    {
        var controls = session.GetPlaybackInfo().Controls;
        var timeline = session.GetTimelineProperties();
        // Só no navegador: pular para o fim de um anúncio do Spotify não é avançar.
        var canSeek = mode == MediaMode.YouTube && controls.IsPlaybackPositionEnabled && timeline.EndTime > timeline.StartTime;
        var media = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(ReadTimeout);
        var cover = media?.Thumbnail is { } thumbnail ? await _artwork.ReadAsync(thumbnail).WaitAsync(ReadTimeout) : null;
        var volume = default(int?);
        WinApi.Try(() => volume = AppVolume.Read(session.SourceAppUserModelId));
        return new MediaState(
            IsOpen: true, IsPlaying(session), controls.IsNextEnabled || canSeek, controls.IsPreviousEnabled || canSeek,
            media?.Title ?? "", media?.Artist ?? "", cover, volume);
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
        if (_manager is { } manager)
        {
            WinApi.Try(() => manager.SessionsChanged -= OnSessionsChanged);
            WinApi.Try(() => manager.CurrentSessionChanged -= OnCurrentChanged);
        }
        _manager = null;
    }

    private void Publish(MediaState state)
    {
        if (state == State) return;
        if (state.IsOpen != State.IsOpen) _logger.LogInformation("Modo {Modo}: player {Situacao}.", _mode, state.IsOpen ? "encontrado" : "não encontrado");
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

    private void OnCurrentChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) =>
        ReadAfter(SettleTime);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        ReadAfter(SettleTime);

    private void OnMediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        ReadAfter(SettleTime);
}
