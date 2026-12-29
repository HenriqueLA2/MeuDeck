using MeuDeck.Core.Config;

namespace MeuDeck.Core.Spotify;

/// <summary>Acesso ao app do Spotify neste PC. No Windows, usa a API de sessões de mídia do sistema.</summary>
public interface ISpotifyPlayer
{
    SpotifyState State { get; }

    /// <summary>O que foi encontrado no PC, para o diagnóstico.</summary>
    string Details { get; }

    event Action? StateChanged;

    /// <summary>Devolve falso se o Spotify não aceitar o comando.</summary>
    Task<bool> SendAsync(SpotifyCommand command, CancellationToken cancellation);
}
