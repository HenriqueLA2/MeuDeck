using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Images;
using MeuDeck.Core.Media;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging.Abstractions;

namespace MeuDeck.Tests;

public sealed class MediaTests : IAsyncLifetime
{
    private const string Play = "spotify-play-pause";
    private const string Next = "spotify-next";
    private const string Previous = "spotify-previous";
    private const string Quieter = "media-volume-down";
    private const string Louder = "media-volume-up";
    private const string Mode = "media-mode";
    private const string YouTubeRed = "#e5383b";
    private const int Background = unchecked((int)0xFFFFFFFF);

    private readonly TestRuntime _test = new(new TestSetup { HasDefaultPanel = true });

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _test.DisposeAsync();

    [Theory]
    [InlineData(Play, MediaCommand.PlayPause)]
    [InlineData(Next, MediaCommand.Next)]
    [InlineData(Previous, MediaCommand.Previous)]
    public async Task Cada_tecla_cuida_do_modo_escolhido(string button, MediaCommand expected)
    {
        _test.Media.Play("Música");
        _test.Media.Play("Vídeo", mode: MediaMode.YouTube);
        Assert.True((await PressAsync(button)).Ok);
        Assert.True((await PressAsync(Mode)).Ok);
        Assert.True((await PressAsync(button)).Ok);
        Assert.Equal([(MediaMode.Spotify, expected), (MediaMode.YouTube, expected)], _test.Media.Commands);
    }

    [Fact]
    public async Task Tecla_de_modo_diz_o_atual_e_as_outras_mudam_de_cor_com_ele()
    {
        _test.Media.Play("Música", cover: FakeMedia.Cover(1));
        _test.Media.Play("Vídeo", cover: FakeMedia.Cover(2), mode: MediaMode.YouTube);
        Assert.Equal(("Modo Spotify", null, null), (StateOf(Mode).Name, StateOf(Mode).Icon, StateOf(Mode).Color));
        Assert.Equal(("Música", FakeMedia.Cover(1).Path, null), (StateOf(Play).Name, StateOf(Play).Image, StateOf(Play).Color));

        await PressAsync(Mode);
        Assert.Equal(("Modo YouTube", "tv-play", YouTubeRed), (StateOf(Mode).Name, StateOf(Mode).Icon, StateOf(Mode).Color));
        Assert.Equal(("Vídeo", FakeMedia.Cover(2).Path, YouTubeRed), (StateOf(Play).Name, StateOf(Play).Image, StateOf(Play).Color));
        Assert.All([Next, Previous, Quieter, Louder], button => Assert.Equal(YouTubeRed, StateOf(button).Color));

        await PressAsync(Mode);
        Assert.Equal(("Modo Spotify", "Música"), (StateOf(Mode).Name, StateOf(Play).Name));
    }

    [Fact]
    public async Task Cor_nome_e_icone_escolhidos_pela_pessoa_nao_mudam_com_o_modo()
    {
        Assert.True(_test.Runtime.Editor.Apply(new Core.Editing.ChangeButton(Mode, "Trocar", "star", "#123456")).Ok);
        Assert.True(_test.Runtime.Editor.Apply(new Core.Editing.ChangeButton(Next, "Pular", "next", "#123456")).Ok);
        await PressAsync(Mode);
        Assert.Equal(MediaMode.YouTube, _test.Runtime.Media.Mode);
        Assert.Equal(new ButtonState(), StateOf(Mode));
        Assert.Null(StateOf(Next).Color);
    }

    /// <summary>Duas teclas, uma para cada modo: acende a do que está valendo.</summary>
    [Fact]
    public async Task Tecla_de_um_modo_so_acende_quando_ele_esta_valendo()
    {
        var spotify = Create("media-mode-spotify");
        var youTube = Create("media-mode-youtube");
        Assert.Equal((true, false), (StateOf(spotify).Open, StateOf(youTube).Open));
        await PressAsync(youTube);
        await PressAsync(youTube); // tocar de novo não volta
        Assert.Equal((false, true), (StateOf(spotify).Open, StateOf(youTube).Open));
        Assert.Null(StateOf(spotify).Color);
        await PressAsync(spotify);
        Assert.Equal(MediaMode.Spotify, _test.Runtime.Media.Mode);
    }

    [Fact]
    public async Task Modo_continua_depois_de_reabrir_e_um_arquivo_estranho_nao_impede_de_abrir()
    {
        await PressAsync(Mode);
        await using (var reopened = new TestRuntime(_test.Folder)) Assert.Equal(MediaMode.YouTube, reopened.Media.Mode);

        var file = Path.Combine(_test.Folder, "media.json");
        foreach (var content in new[] { "{ \"version\": 99, \"mode\": \"rádio\" }", "{ \"version\": 1, \"mode\": \"rádio\" }", "não é json" })
        {
            File.WriteAllText(file, content);
            File.Delete(file + ".bak");
            await using var reopened = new TestRuntime(_test.Folder);
            Assert.Equal(MediaMode.Spotify, reopened.Media.Mode);
        }
    }

    [Fact]
    public async Task Com_o_spotify_fechado_a_tecla_de_tocar_abre_o_programa()
    {
        Assert.Equal((true, false, null), (StateOf(Play).Available, StateOf(Play).Open, StateOf(Play).Busy));
        var result = await PressAsync(Play);
        Assert.Equal((true, "Abrindo o Spotify."), (result.Ok, result.Message));
        Assert.Equal(1, _test.Media.Openings);
        _test.Media.Change(MediaState.Closed with { IsOpening = true });
        Assert.Equal((true, "Abrindo o Spotify"), (StateOf(Play).Busy, StateOf(Play).Name));

        _test.Media.IsSpotifyInstalled = false;
        Assert.Contains("não está instalado", (await PressAsync(Play)).Message);

        // As outras não abrem nada: quem toca em "próxima" quer pular uma música que já está tocando.
        Assert.False(StateOf(Next).Available);
        Assert.Contains("tecla de tocar", (await PressAsync(Next)).Message);
        Assert.Contains("tecla de tocar", (await PressAsync(Louder)).Message);
        Assert.Equal(2, _test.Media.Openings);
        Assert.Empty(_test.Media.Commands);
    }

    [Fact]
    public async Task Sem_video_nenhum_as_teclas_ficam_em_repouso_e_nao_abrem_nada()
    {
        _test.Media.Play("Música");
        await PressAsync(Mode);
        Assert.All([Play, Next, Previous, Quieter, Louder], button => Assert.False(StateOf(button).Available));
        Assert.Contains("Nenhum vídeo", (await PressAsync(Play)).Message);
        Assert.Equal(0, _test.Media.Openings);
        Assert.Empty(_test.Media.Commands);
    }

    [Fact]
    public async Task Avisa_quando_o_player_nao_permite_avancar_ou_recusa()
    {
        _test.Media.Change(MediaState.Closed with { IsOpen = true, Title = "Anúncio" });
        Assert.Contains("avançar", (await PressAsync(Next)).Message);
        Assert.Contains("voltar", (await PressAsync(Previous)).Message);
        Assert.Empty(_test.Media.Commands);

        _test.Media.Play("Música");
        _test.Media.Accepts = false;
        Assert.False((await PressAsync(Next)).Ok);
        Assert.False((await PressAsync(Louder)).Ok);
    }

    [Fact]
    public async Task Volume_aparece_nas_teclas_e_anda_em_passos_menores_perto_do_silencio()
    {
        _test.Media.Play("Música");
        Assert.Equal(("50%", "50%"), (StateOf(Quieter).Name, StateOf(Louder).Name));
        await PressAsync(Louder);
        Assert.Equal("60%", StateOf(Quieter).Name);
        foreach (var _ in Enumerable.Range(0, 11)) await PressAsync(Quieter);
        Assert.Equal([60, 50, 40, 30, 20, 15, 10, 5, 2, 0, 0, 0], _test.Media.Volumes);
    }

    /// <summary>O volume pode ter parado entre dois níveis, se foi mudado no Windows.</summary>
    [Theory]
    [InlineData(33, true, 40)]
    [InlineData(33, false, 30)]
    [InlineData(97, true, 100)]
    [InlineData(100, true, 100)]
    [InlineData(1, false, 0)]
    [InlineData(0, false, 0)]
    public void Volume_vai_para_o_nivel_seguinte(int volume, bool louder, int expected) =>
        Assert.Equal(expected, VolumeSteps.Next(volume, louder));

    /// <summary>O volume muda no Windows sem ninguém avisar. Conferir custa pouco, mas só vale a pena com alguém olhando.</summary>
    [Fact]
    public async Task So_confere_o_volume_com_um_celular_conectado_e_uma_falha_nao_para_as_proximas()
    {
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(0, _test.Media.Looks);

        var checks = 0;
        await using var watch = new Core.Server.PanelWatch(() => true, TimeSpan.FromMilliseconds(10), () =>
        {
            checks++;
            throw new InvalidOperationException("O Windows não respondeu.");
        }, NullLogger<Core.Server.PanelWatch>.Instance);
        watch.Start();
        for (var i = 0; i < 200 && checks < 3; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(checks >= 3);
    }

    [Fact]
    public void Cada_modo_escolhe_a_propria_sessao_do_windows()
    {
        MediaSession chrome = new("Chrome", false), edge = new("MSEdge", false), spotify = new("Spotify.exe", false);
        MediaSession store = new("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", true);
        Assert.Null(MediaSessions.Choose(MediaMode.Spotify, [chrome with { IsPlaying = true }], null));
        Assert.Null(MediaSessions.Choose(MediaMode.YouTube, [spotify with { IsPlaying = true }, store], null));
        Assert.Equal(1, MediaSessions.Choose(MediaMode.Spotify, [chrome with { IsPlaying = true, IsCurrent = true }, spotify], null));
        Assert.Equal(1, MediaSessions.Choose(MediaMode.Spotify, [spotify, store], null));

        // Quem está tocando vem primeiro; com todos parados, continua o último; sem um último, o que o Windows escolheria.
        Assert.Equal(2, MediaSessions.Choose(MediaMode.YouTube, [spotify, chrome with { IsCurrent = true }, edge with { IsPlaying = true }], "Chrome"));
        Assert.Equal(1, MediaSessions.Choose(MediaMode.YouTube, [chrome with { IsCurrent = true }, edge], "MSEdge"));
        Assert.Equal(1, MediaSessions.Choose(MediaMode.YouTube, [chrome, edge with { IsCurrent = true }], "Firefox"));
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify", true)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify", true)]
    [InlineData("Chrome", "chrome", true)]
    [InlineData("MSEdge", "msedge", true)]
    [InlineData("Brave", "brave", true)]
    [InlineData("OperaSoftware.OperaGXWebBrowser.1234", "opera", true)]
    [InlineData("308046B0AF4A39CB", "firefox", true)]
    [InlineData("308046B0AF4A39CB", "chrome", false)]
    [InlineData("Chrome", "msedge", false)]
    [InlineData("Chrome", "ch", false)]
    [InlineData("Chrome", "Spotify", false)]
    public void Volume_e_o_do_programa_da_sessao(string app, string process, bool expected) =>
        Assert.Equal(expected, MediaSessions.BelongsTo(app, process));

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

    private ButtonState StateOf(string button) => _test.Runtime.Live.Buttons[button];

    private string Create(string offer)
    {
        var result = _test.Runtime.Editor.Apply(new Core.Editing.CreateButton("main", "", "music", "#1db954", offer));
        Assert.True(result.Ok, result.Message);
        return result.Id!;
    }

    private Task<ActionResult> PressAsync(string button) =>
        _test.Runtime.Actions.PressAsync(button, new Press(new PairedDevice("id", "Celular", "", default, default)), CancellationToken.None);
}
