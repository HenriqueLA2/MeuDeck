using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Security;
using MeuDeck.Core.Images;
using MeuDeck.Core.Spotify;

namespace MeuDeck.Tests;

public sealed class SpotifyTests
{
    private const int Background = unchecked((int)0xFFFFFFFF);

    [Theory]
    [InlineData("spotify-play-pause", SpotifyCommand.PlayPause)]
    [InlineData("spotify-next", SpotifyCommand.Next)]
    [InlineData("spotify-previous", SpotifyCommand.Previous)]
    public async Task Cada_botao_envia_o_seu_comando(string button, SpotifyCommand expected)
    {
        await using var test = new TestRuntime();
        test.Spotify.Play("Música");
        Assert.True((await PressAsync(test, button)).Ok);
        Assert.Equal([expected], test.Spotify.Commands);
    }

    [Fact]
    public async Task Sem_o_spotify_o_botao_explica_o_que_fazer_e_nao_envia_nada()
    {
        await using var test = new TestRuntime();
        var result = await PressAsync(test, "spotify-play-pause");
        Assert.False(result.Ok);
        Assert.Contains("Abra o app", result.Message);
        Assert.Empty(test.Spotify.Commands);
    }

    [Fact]
    public async Task Avisa_quando_o_spotify_nao_permite_avancar_ou_recusa()
    {
        await using var test = new TestRuntime();
        test.Spotify.Change(SpotifyState.Closed with { IsOpen = true, Title = "Anúncio" });
        Assert.Contains("avançar", (await PressAsync(test, "spotify-next")).Message);
        Assert.Contains("voltar", (await PressAsync(test, "spotify-previous")).Message);
        Assert.Empty(test.Spotify.Commands);

        test.Spotify.Play("Música");
        test.Spotify.Accepts = false;
        Assert.False((await PressAsync(test, "spotify-next")).Ok);
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1 }, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67 }, null)]
    [InlineData(new byte[0], null)]
    public void Capa_so_e_aceita_em_formatos_de_imagem_conhecidos(byte[] content, string? expected) =>
        Assert.Equal(expected, PanelImage.TryCreate(content)?.ContentType);

    [Theory]
    [InlineData(34, 1, 233)]
    [InlineData(33, 0, 234)]
    [InlineData(20, 2, 260)]
    public void Encontra_a_capa_dentro_da_moldura_do_spotify(int x, int y, int size) =>
        Assert.Equal(new ArtworkArea(x, y, size), ArtworkFinder.Find(Framed(x, y, size, Background), 300, 300));

    [Fact]
    public void Moldura_transparente_tambem_e_reconhecida() =>
        Assert.Equal(new ArtworkArea(34, 1, 233), ArtworkFinder.Find(Framed(34, 1, 233, 0), 300, 300));

    [Fact]
    public void Capa_inteira_nao_e_recortada() => Assert.Null(ArtworkFinder.Find(Framed(0, 0, 300, Background), 300, 300));

    [Fact]
    public void Capa_com_moldura_propria_em_volta_nao_e_recortada() =>
        Assert.Null(ArtworkFinder.Find(Framed(30, 30, 240, Background), 300, 300));

    [Fact]
    public void Imagem_lisa_ou_de_outro_formato_nao_e_recortada()
    {
        Assert.Null(ArtworkFinder.Find(new int[300 * 300], 300, 300));
        Assert.Null(ArtworkFinder.Find(new int[300 * 200], 300, 200));
    }

    /// <summary>Uma capa colorida em um fundo liso, com o "logotipo" embaixo, por baixo da capa.</summary>
    private static int[] Framed(int left, int top, int size, int background)
    {
        var pixels = new int[300 * 300];
        Array.Fill(pixels, background);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
                pixels[(top + y) * 300 + left + x] = unchecked((int)0xFF000000) | (x % 200) << 16 | (y % 200) << 8 | 40;
        }
        for (var y = 260; y < 280 && top + size < 255; y++)
        {
            for (var x = 110; x < 190; x++) pixels[y * 300 + x] = unchecked((int)0xFF191414);
        }
        return pixels;
    }

    private static Task<ActionResult> PressAsync(TestRuntime test, string button) =>
        test.Runtime.Actions.PressAsync(button, new PairedDevice("id", "Celular", "", default, default), CancellationToken.None);
}
