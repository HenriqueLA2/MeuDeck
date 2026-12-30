using MeuDeck.Core.Images;

namespace MeuDeck.Core.Spotify;

/// <summary>O que o Spotify está fazendo agora.</summary>
/// <param name="IsOpen">O app está aberto e já tocou algo; antes disso o Windows não o enxerga.</param>
public sealed record SpotifyState(
    bool IsOpen, bool IsPlaying, bool CanGoNext, bool CanGoBack, string Title, string Artist, PanelImage? Cover)
{
    public static SpotifyState Closed { get; } = new(false, false, false, false, "", "", null);
}
