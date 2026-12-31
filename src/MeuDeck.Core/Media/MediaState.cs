using MeuDeck.Core.Images;

namespace MeuDeck.Core.Media;

/// <summary>O que o player do modo atual está fazendo.</summary>
/// <param name="IsOpen">O Windows enxerga o player. Um programa aberto só aparece para ele depois de tocar algo.</param>
/// <param name="Volume">De 0 a 100, ou nulo enquanto o player não fizer som.</param>
/// <param name="IsOpening">O Spotify está abrindo a pedido do celular, e o play vem em seguida.</param>
public sealed record MediaState(
    bool IsOpen, bool IsPlaying, bool CanGoNext, bool CanGoBack, string Title, string Artist, PanelImage? Cover,
    int? Volume = null, bool IsOpening = false)
{
    public static MediaState Closed { get; } = new(false, false, false, false, "", "", null);
}
