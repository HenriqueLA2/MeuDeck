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

        Assert.Contains("Transmissão", File.ReadAllText(Path.Combine(first.Folder, "config.json")));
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
        File.WriteAllText(Path.Combine(first.Folder, "config.json"), stage1);

        await using var second = new TestRuntime(first.Folder);
        var config = second.Runtime.Config.Current;

        Assert.Equal(DeckConfig.CurrentVersion, config.Version);
        Assert.Equal(["Minha página", "Outra"], config.Pages.Select(page => page.Name));
        Assert.Equal(["Anterior", "Tocar", "Próxima", "Meu teste"], config.Pages[0].Buttons.Select(button => button.Name));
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
        var saved = File.ReadAllText(Path.Combine(test.Folder, "config.json"));
        Assert.Contains("\"command\": \"playPause\"", saved);
    }

    [Theory]
    [InlineData("{ isto não é json")]
    [InlineData("""{ "version": 1 }""")]
    [InlineData("""{ "version": 1, "pages": [ { "id": "p", "name": "P", "buttons": [ { "id": "b", "name": "B", "icon": "i", "color": "#fff", "action": { "type": "executar-comando", "command": "cmd.exe" } } ] } ] }""")]
    public async Task Arquivo_ilegivel_e_guardado_e_a_copia_de_seguranca_assume(string damaged)
    {
        await using var first = new TestRuntime();
        var path = Path.Combine(first.Folder, "config.json");
        var page = new DeckPage("p", "Minha página", []);
        first.Runtime.Config.Save(new DeckConfig(DeckConfig.CurrentVersion, [page]));
        first.Runtime.Config.Save(new DeckConfig(DeckConfig.CurrentVersion, [page, page with { Id = "q" }]));
        File.WriteAllText(path, damaged);

        await using var second = new TestRuntime(first.Folder);

        Assert.Equal("Minha página", Assert.Single(second.Runtime.Config.Current.Pages).Name);
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(first.Folder, "config.json.damaged-*"))));
    }
}
