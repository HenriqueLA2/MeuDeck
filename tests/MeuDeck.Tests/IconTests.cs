using MeuDeck.Core.Images;

namespace MeuDeck.Tests;

public sealed class IconTests
{
    [Theory]
    [InlineData(0, 0, 100, 100, 0, 0, 100)] // já ocupa tudo
    [InlineData(26, 26, 48, 48, 26, 26, 48)] // ícone antigo, solto no meio
    [InlineData(0, 0, 48, 48, 0, 0, 48)] // ou no canto
    [InlineData(10, 40, 80, 20, 10, 10, 80)] // mais largo do que alto: continua quadrado
    [InlineData(80, 0, 20, 100, 0, 0, 100)] // encostado na borda: o quadrado não sai do quadro
    public void Sobra_transparente_e_descartada(int x, int y, int width, int height, int left, int top, int side)
    {
        var pixels = new int[100 * 100];
        for (var row = y; row < y + height; row++) pixels.AsSpan(row * 100 + x, width).Fill(unchecked((int)0xFF336699));
        Assert.Equal(new IconArea(left, top, side), IconTrimmer.Find(pixels, 100));
    }

    [Fact]
    public void Icone_vazio_fica_como_esta() => Assert.Equal(new IconArea(0, 0, 100), IconTrimmer.Find(new int[100 * 100], 100));
}
