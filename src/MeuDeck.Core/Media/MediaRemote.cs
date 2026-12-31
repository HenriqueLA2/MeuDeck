using MeuDeck.Core.Config;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Media;

internal sealed record MediaSettings(int Version, MediaMode Mode);

/// <summary>O que as teclas de música e vídeo controlam. O modo vale para todos os celulares e continua depois de reiniciar.</summary>
public sealed class MediaRemote
{
    private const int CurrentVersion = 1;

    private readonly IMediaPlayer _player;
    private readonly JsonFile<MediaSettings> _file;
    private readonly ILogger _logger;

    public MediaRemote(string path, IMediaPlayer player, ILogger<MediaRemote> logger)
    {
        (_player, _logger) = (player, logger);
        _file = new JsonFile<MediaSettings>(path, CurrentVersion, logger);
        try
        {
            _player.Mode = _file.Load()?.Mode ?? MediaMode.Spotify;
        }
        catch (DataFileException ex)
        {
            // Não é motivo para o painel não abrir: a pessoa escolhe o modo de novo.
            logger.LogWarning(ex, "Não deu para ler o modo das teclas de mídia.");
        }
        _player.StateChanged += () => Changed?.Invoke();
    }

    public MediaMode Mode => _player.Mode;

    public MediaState State => _player.State;

    public string Details => _player.Details;

    /// <summary>Mudou o modo ou o que está tocando.</summary>
    public event Action? Changed;

    public void Switch(MediaMode mode)
    {
        if (mode == Mode) return;
        _player.Mode = mode;
        _logger.LogInformation("Teclas de mídia no modo {Modo}.", mode);
        Changed?.Invoke();
        try
        {
            _file.Save(new MediaSettings(CurrentVersion, mode));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Não foi possível guardar o modo. Ele vale até o MeuDeck fechar.");
        }
    }

    public Task<bool> SendAsync(MediaCommand command, CancellationToken cancellation) => _player.SendAsync(command, cancellation);

    public Task<bool> SetVolumeAsync(int volume, CancellationToken cancellation) => _player.SetVolumeAsync(volume, cancellation);

    public Task<bool> OpenSpotifyAsync(CancellationToken cancellation) => _player.OpenSpotifyAsync(cancellation);

    public void Refresh() => _player.Refresh();
}
