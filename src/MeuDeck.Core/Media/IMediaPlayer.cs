using MeuDeck.Core.Config;

namespace MeuDeck.Core.Media;

/// <summary>Acesso ao que toca neste PC. No Windows, usa a API de sessões de mídia e o misturador de volume do sistema.</summary>
public interface IMediaPlayer
{
    /// <summary>De quem cuidar. Depois de mudar, <see cref="State"/> leva um instante para acompanhar.</summary>
    MediaMode Mode { get; set; }

    MediaState State { get; }

    /// <summary>O que foi encontrado no PC, para o diagnóstico.</summary>
    string Details { get; }

    event Action? StateChanged;

    /// <summary>Devolve falso se o player não aceitar o comando.</summary>
    Task<bool> SendAsync(MediaCommand command, CancellationToken cancellation);

    /// <summary>Muda o volume só do player, no misturador do Windows. Devolve falso se ele não estiver fazendo som.</summary>
    /// <param name="volume">De 0 a 100.</param>
    Task<bool> SetVolumeAsync(int volume, CancellationToken cancellation);

    /// <summary>Abre o Spotify e dá o play assim que ele deixar. Devolve falso se ele não está instalado.</summary>
    Task<bool> OpenSpotifyAsync(CancellationToken cancellation);

    /// <summary>Confere o que o Windows não avisa, como o volume mudado em outro lugar.</summary>
    void Refresh();
}
