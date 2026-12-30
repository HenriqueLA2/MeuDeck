namespace MeuDeck.Core.Images;

/// <summary>Quadrado ocupado pelo desenho dentro de um ícone.</summary>
public readonly record struct IconArea(int X, int Y, int Size);

/// <summary>
/// Programas antigos só têm ícones pequenos, que o Windows entrega soltos em um quadro grande e vazio.
/// Sem a sobra transparente, todos ocupam a tecla por igual.
/// </summary>
public static class IconTrimmer
{
    private const int VisibleAlpha = 8;

    /// <param name="pixels">Pixels em ARGB, linha por linha, em um quadro quadrado.</param>
    public static IconArea Find(ReadOnlySpan<int> pixels, int size)
    {
        var (left, top, right, bottom) = (size, size, -1, -1);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if ((pixels[y * size + x] >>> 24) < VisibleAlpha) continue;
                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            }
        }
        if (right < 0) return new IconArea(0, 0, size); // todo transparente: não há o que recortar

        // Um quadrado em volta do desenho, sem sair do quadro nem deformar o que é mais largo ou mais alto.
        var side = Math.Max(right - left, bottom - top) + 1;
        var x0 = Math.Clamp((left + right + 1 - side) / 2, 0, size - side);
        var y0 = Math.Clamp((top + bottom + 1 - side) / 2, 0, size - side);
        return new IconArea(x0, y0, side);
    }
}
