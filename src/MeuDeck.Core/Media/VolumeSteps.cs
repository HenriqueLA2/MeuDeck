namespace MeuDeck.Core.Media;

/// <summary>
/// Os níveis por onde o volume passa a cada toque. Perto do silêncio, uma diferença pequena já se ouve muito; perto
/// do máximo, quase nada.
/// </summary>
public static class VolumeSteps
{
    private static readonly int[] Levels = [0, 2, 5, 10, 15, 20, 30, 40, 50, 60, 70, 80, 90, 100];

    public static int Next(int volume, bool louder) => louder
        ? Levels.FirstOrDefault(level => level > volume, 100)
        : Levels.LastOrDefault(level => level < volume, 0);
}
