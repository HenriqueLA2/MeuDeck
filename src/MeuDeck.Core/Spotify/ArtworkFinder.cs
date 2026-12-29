namespace MeuDeck.Core.Spotify;

/// <summary>Quadrado ocupado pela capa dentro da imagem.</summary>
public readonly record struct ArtworkArea(int X, int Y, int Size);

/// <summary>
/// O Spotify entrega ao Windows uma imagem com a capa menor, encostada no topo, e o logotipo dele
/// embaixo. Aqui a capa é localizada pelas margens lisas das laterais, sem depender de medidas fixas,
/// que podem mudar a qualquer atualização do app.
/// </summary>
public static class ArtworkFinder
{
    private const double MinSideMargin = 0.05;
    private const double MaxSideMargin = 0.20;
    private const double MaxTopMargin = 0.015;
    private const int MaxMarginDifference = 2;
    private const int ColorTolerance = 14;
    private const int VisibleAlpha = 16;

    /// <param name="pixels">Pixels em ARGB, linha por linha.</param>
    /// <returns>A área da capa, ou nulo se a imagem inteira já for a capa.</returns>
    public static ArtworkArea? Find(ReadOnlySpan<int> pixels, int width, int height)
    {
        if (width != height || pixels.Length != width * height) return null;

        var background = pixels[0];
        var left = 0;
        while (left < width / 2 && IsColumnFlat(pixels, width, left, background)) left++;
        var right = 0;
        while (right < width / 2 && IsColumnFlat(pixels, width, width - 1 - right, background)) right++;

        // Uma capa com moldura própria tem margem também no topo; a imagem do Spotify, não.
        var hasSideMargins = left >= width * MinSideMargin && left <= width * MaxSideMargin
            && Math.Abs(left - right) <= MaxMarginDifference;
        if (!hasSideMargins) return null;

        var size = width - left - right;
        var top = 0;
        while (top < height && IsRowFlat(pixels.Slice(top * width + left, size), background)) top++;
        return top <= height * MaxTopMargin ? new ArtworkArea(left, top, size) : null;
    }

    private static bool IsColumnFlat(ReadOnlySpan<int> pixels, int width, int column, int background)
    {
        for (var i = column; i < pixels.Length; i += width)
        {
            if (!IsSameColor(pixels[i], background)) return false;
        }
        return true;
    }

    private static bool IsRowFlat(ReadOnlySpan<int> row, int background)
    {
        foreach (var pixel in row)
        {
            if (!IsSameColor(pixel, background)) return false;
        }
        return true;
    }

    /// <summary>A tolerância cobre o ruído da compressão JPEG; pixels transparentes contam como iguais.</summary>
    private static bool IsSameColor(int a, int b)
    {
        var (alphaA, alphaB) = (Channel(a, 24), Channel(b, 24));
        if (alphaA < VisibleAlpha && alphaB < VisibleAlpha) return true;
        return Math.Abs(alphaA - alphaB) <= ColorTolerance
            && Math.Abs(Channel(a, 16) - Channel(b, 16)) <= ColorTolerance
            && Math.Abs(Channel(a, 8) - Channel(b, 8)) <= ColorTolerance
            && Math.Abs(Channel(a, 0) - Channel(b, 0)) <= ColorTolerance;
    }

    private static int Channel(int color, int shift) => (color >> shift) & 0xFF;
}
