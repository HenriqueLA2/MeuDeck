using MeuDeck.Core.Config;

namespace MeuDeck.Tests;

public sealed class ConfigTests
{
    [Fact]
    public async Task Botoes_sobrevivem_a_reinicios_com_acentos_legiveis()
    {
        await using var first = new TestRuntime();
        first.Runtime.Config.Save(new DeckConfig(1,
            [new DeckPage("p", "Transmissão", [new DeckButton("b", "Início", "signal", "#ff0000", new TestAction())])]));

        Assert.Contains("Transmissão", File.ReadAllText(Path.Combine(first.Folder, "config.json")));
        await using var second = new TestRuntime(first.Folder);
        Assert.Equal("Início", second.Runtime.Config.Current.FindButton("b")?.Name);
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
        first.Runtime.Config.Save(new DeckConfig(1, [page]));
        first.Runtime.Config.Save(new DeckConfig(1, [page, page with { Id = "q" }]));
        File.WriteAllText(path, damaged);

        await using var second = new TestRuntime(first.Folder);

        Assert.Equal("Minha página", Assert.Single(second.Runtime.Config.Current.Pages).Name);
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(first.Folder, "config.json.damaged-*"))));
    }
}
