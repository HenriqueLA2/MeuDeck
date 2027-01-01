using MeuDeck.Core.Config;

namespace MeuDeck.Tests;

public sealed class ConfigTests
{
    [Fact]
    public async Task Botoes_sobrevivem_a_reinicios_com_acentos_legiveis()
    {
        await using var first = new TestRuntime();
        first.Runtime.Config.Save(new DeckConfig(DeckConfig.CurrentVersion,
            [new DeckPage("p", "Transmissão", [new DeckButton("b", "Início", "signal", "#ff0000", new TestAction())])]));

        Assert.Contains("Transmissão", File.ReadAllText(Path.Combine(first.Folder, "panel.json")));
        await using var second = new TestRuntime(first.Folder);
        Assert.Equal("Início", second.Runtime.Config.Current.FindButton("b")?.Name);
    }

    [Fact]
    public async Task Config_da_etapa_1_ganha_os_botoes_do_spotify_sem_perder_os_seus()
    {
        const string stage1 = """
            { "version": 1, "pages": [
              { "id": "main", "name": "Minha página", "buttons": [
                { "id": "test-connection", "name": "Meu teste", "icon": "signal", "color": "#ff0000", "action": { "type": "test" } } ] },
              { "id": "outra", "name": "Outra", "buttons": [] } ] }
            """;
        await using var first = new TestRuntime();
        Inherit(first.Folder, stage1);

        await using var second = new TestRuntime(first.Folder);
        var config = second.Runtime.Config.Current;

        Assert.Equal(DeckConfig.CurrentVersion, config.Version);
        Assert.Equal(["Minha página", "Outra"], config.Pages.Select(page => page.Name));
        Assert.Equal(
            ["Anterior", "Tocar", "Próxima", "Volume −", "Volume +", "Modo", "Meu teste"], config.Pages[0].Buttons.Select(button => button.Name));
    }

    /// <summary>A 1.0 apagaria um painel com ações que ela não conhece. Por isso o novo vai para outro arquivo.</summary>
    [Fact]
    public async Task Painel_de_uma_versao_anterior_e_aproveitado_e_o_arquivo_dela_fica_como_estava()
    {
        const string old = """
            { "version": 4, "pages": [
              { "id": "main", "name": "Cenas", "buttons": [
                { "id": "a", "name": "Início", "icon": "scene", "color": "#7048e8", "action": { "type": "obsScene", "scene": "Início" } } ] },
              { "id": "musica", "name": "Música", "buttons": [
                { "id": "b", "name": "Pular", "icon": "next", "color": "#1db954", "action": { "type": "spotify", "command": "next" } },
                { "id": "c", "name": "Aviso", "icon": "bell", "color": "#2f6bff", "action": { "type": "test" } } ] } ] }
            """;
        await using var first = new TestRuntime();
        Inherit(first.Folder, old);

        await using (var second = new TestRuntime(first.Folder))
        {
            var pages = second.Runtime.Config.Current.Pages;
            Assert.Equal(["Início"], pages[0].Buttons.Select(button => button.Name));
            // As novas acompanham as da música, sem tirar nenhuma do lugar.
            Assert.Equal(["Pular", "Volume −", "Volume +", "Modo", "Aviso"], pages[1].Buttons.Select(button => button.Name));
            Assert.True(second.Runtime.Editor.Apply(new Core.Editing.RenamePage("main", "Transmissão")).Ok);
            Assert.True(second.Runtime.Editor.Apply(new Core.Editing.DeleteButton("media-mode")).Ok);
        }
        Assert.Equal(old, File.ReadAllText(Path.Combine(first.Folder, "config.json")));

        await using var third = new TestRuntime(first.Folder);
        Assert.Equal("Transmissão", third.Runtime.Config.Current.Pages[0].Name);
        Assert.Null(third.Runtime.Config.Current.FindButton("media-mode")); // o que foi excluído não volta
    }

    [Fact]
    public async Task Instalacao_nova_comeca_com_musica_volume_modo_e_o_teste()
    {
        await using var test = new TestRuntime(new TestSetup { HasDefaultPanel = true });
        Assert.Equal(
            ["Anterior", "Tocar", "Próxima", "Volume −", "Volume +", "Modo", "Testar conexão"],
            Assert.Single(test.Runtime.Config.Current.Pages).Buttons.Select(button => button.Name));
        Assert.False(File.Exists(Path.Combine(test.Folder, "config.json")));
    }

    [Fact]
    public async Task Quem_tirou_as_teclas_do_spotify_nao_ganha_outras_de_musica()
    {
        await using var first = new TestRuntime();
        Inherit(first.Folder, """{ "version": 4, "pages": [ { "id": "main", "name": "Principal", "buttons": [] } ] }""");
        await using var second = new TestRuntime(first.Folder);
        Assert.Empty(second.Runtime.Config.Current.Pages[0].Buttons);
    }

    /// <summary>Deixa a pasta como uma versão até a 1.2 deixaria.</summary>
    private static void Inherit(string folder, string content)
    {
        File.Delete(Path.Combine(folder, "panel.json"));
        File.WriteAllText(Path.Combine(folder, "config.json"), content);
    }

    /// <summary>Uma palavra que esta versão não conhece não pode custar o painel inteiro.</summary>
    [Fact]
    public async Task Tema_de_uma_versao_mais_nova_nao_impede_o_painel_de_abrir()
    {
        await using var first = new TestRuntime();
        var file = Path.Combine(first.Folder, "panel.json");
        var panel = first.Runtime.Config.Current;
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"version\": 5,", "\"version\": 5, \"theme\": \"tema-do-futuro\","));

        await using var again = new TestRuntime(first.Folder);
        Assert.Null(again.Runtime.Config.Loss);
        Assert.Equal("tema-do-futuro", again.Runtime.Config.Current.Theme);
        Assert.Equal(panel.Pages[0].Buttons, again.Runtime.Config.Current.Pages[0].Buttons);
    }

    [Fact]
    public async Task Botao_pronto_excluido_nao_volta_ao_reabrir()
    {
        await using var first = new TestRuntime();
        var config = first.Runtime.Config.Current;
        var withoutNext = config.Pages[0].Buttons.Where(button => button.Id != "spotify-next").ToList();
        first.Runtime.Config.Save(config with { Pages = [config.Pages[0] with { Buttons = withoutNext }] });

        await using var second = new TestRuntime(first.Folder);
        Assert.Null(second.Runtime.Config.Current.FindButton("spotify-next"));
        Assert.NotNull(second.Runtime.Config.Current.FindButton("spotify-previous"));
    }

    [Fact]
    public async Task Acao_do_spotify_e_gravada_de_forma_legivel()
    {
        await using var test = new TestRuntime();
        var saved = File.ReadAllText(Path.Combine(test.Folder, "panel.json"));
        Assert.Contains("\"command\": \"playPause\"", saved);
    }

    [Theory]
    [InlineData("{ isto não é json")]
    [InlineData("""{ "version": 1 }""")]
    [InlineData("""{ "version": 1, "pages": [ { "id": "p", "name": "P", "buttons": [ { "id": "b", "name": "B", "icon": "i", "color": "#fff", "action": { "type": "executar-comando", "command": "cmd.exe" } } ] } ] }""")]
    public async Task Arquivo_ilegivel_e_guardado_e_a_copia_de_seguranca_assume(string damaged)
    {
        await using var first = new TestRuntime();
        var path = Path.Combine(first.Folder, "panel.json");
        var page = new DeckPage("p", "Minha página", []);
        first.Runtime.Config.Save(new DeckConfig(DeckConfig.CurrentVersion, [page]));
        first.Runtime.Config.Save(new DeckConfig(DeckConfig.CurrentVersion, [page, page with { Id = "q" }]));
        File.WriteAllText(path, damaged);

        await using var second = new TestRuntime(first.Folder);

        Assert.Equal("Minha página", Assert.Single(second.Runtime.Config.Current.Pages).Name);
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(first.Folder, "panel.json.damaged-*"))));
        Assert.Contains("cópia anterior", Assert.Single(second.Runtime.OpeningProblems));
    }

    /// <summary>Ao ligar o PC, um antivírus pode segurar os arquivos bem na hora em que o MeuDeck abre.</summary>
    [Theory]
    [InlineData("panel.json")]
    [InlineData("security.json")]
    public async Task Arquivo_em_uso_por_instantes_e_lido_inteiro(string name)
    {
        await using var first = new TestRuntime();
        var (_, token) = first.Runtime.Devices.Register("Meu celular");
        first.Runtime.Config.Save(new DeckConfig(DeckConfig.CurrentVersion, [new DeckPage("p", "Recém-criada", [])]));

        var inUse = Hold(Path.Combine(first.Folder, name));
        var release = Task.Delay(400).ContinueWith(_ => inUse.Dispose(), TaskScheduler.Default);
        await using var second = new TestRuntime(first.Folder);
        await release;

        Assert.Equal("Recém-criada", Assert.Single(second.Runtime.Config.Current.Pages).Name);
        Assert.NotNull(second.Runtime.Devices.Authenticate(token));
        Assert.Empty(second.Runtime.OpeningProblems);
        Assert.Empty(Directory.GetFiles(first.Folder, "*.damaged-*"));
    }

    [Fact]
    public async Task Arquivo_que_continua_em_uso_impede_de_abrir_em_vez_de_comecar_outro()
    {
        await using var first = new TestRuntime();
        var path = Path.Combine(first.Folder, "panel.json");
        var before = File.ReadAllText(path);
        using (Hold(path))
        {
            var problem = Assert.Throws<DataFileException>(() => new TestRuntime(first.Folder));
            Assert.True(problem.CanRetry);
            Assert.Contains("panel.json", problem.Message);
        }
        Assert.Equal(before, File.ReadAllText(path));
        await using var second = new TestRuntime(first.Folder); // liberado o arquivo, abre normalmente
    }

    /// <summary>Abrir por engano um .exe antigo não pode apagar o que a versão nova guardou.</summary>
    [Theory]
    [InlineData("panel.json", "pages")]
    [InlineData("security.json", "devices")]
    public async Task Arquivo_de_uma_versao_mais_nova_nao_e_tocado(string name, string property)
    {
        await using var first = new TestRuntime();
        var path = Path.Combine(first.Folder, name);
        var newer = $$"""{ "version": 99, "{{property}}": [ { "novidade": { "type": "ainda-nao-existe" } } ] }""";
        File.WriteAllText(path, newer);

        var problem = Assert.Throws<DataFileException>(() => new TestRuntime(first.Folder));

        Assert.False(problem.CanRetry);
        Assert.Contains("versão mais nova", problem.Message);
        Assert.Equal(newer, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(first.Folder, "*.damaged-*"));
    }

    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
}
