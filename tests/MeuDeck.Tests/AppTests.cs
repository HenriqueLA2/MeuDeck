using MeuDeck.Core.Actions;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Config;
using MeuDeck.Core.Images;
using MeuDeck.Core.Security;
using MeuDeck.Core.Server;
using Microsoft.Extensions.Logging.Abstractions;

namespace MeuDeck.Tests;

public sealed class AppTests : IAsyncDisposable
{
    private static readonly AppChoice Browser = new("Navegador", @"C:\Programas\navegador.exe", FakeMedia.Cover(1));
    private static readonly AppChoice Chat = new("Bate-papo", @"shell:AppsFolder\Chat", null);

    private readonly TestRuntime _test = new();

    public ValueTask DisposeAsync() => _test.DisposeAsync();

    [Fact]
    public void Aplicativo_marcado_ganha_um_botao_antes_do_de_teste()
    {
        _test.Runtime.Apps.Choose([Browser, Chat]);
        Assert.Equal(["Anterior", "Tocar", "Próxima", "Navegador", "Bate-papo", "Testar conexão"], ButtonNames());
        Assert.Equal(FakeMedia.Cover(1).Path, StateOf("Navegador").IconImage);
        Assert.Null(StateOf("Bate-papo").IconImage);
    }

    [Fact]
    public async Task Tocar_abre_o_aplicativo_da_lista()
    {
        _test.Runtime.Apps.Choose([Browser, Chat]);
        Assert.Equal(new ActionResult(true), await PressAsync("Bate-papo"));
        Assert.Equal([Chat.Target], _test.Desktop.Opened);
    }

    [Fact]
    public void Desmarcar_retira_o_botao_e_mantem_os_outros()
    {
        _test.Runtime.Apps.Choose([Browser, Chat]);
        var chat = Find("Bate-papo");
        _test.Runtime.Apps.Choose([Chat with { Target = Chat.Target.ToUpperInvariant() }]);
        Assert.Equal(["Anterior", "Tocar", "Próxima", "Bate-papo", "Testar conexão"], ButtonNames());
        Assert.Equal(chat.Id, Find("Bate-papo").Id);
        Assert.Empty(Directory.GetFiles(Path.Combine(_test.Folder, "icons")));
    }

    /// <summary>Desmarcar por engano não pode custar o que a pessoa personalizou.</summary>
    [Fact]
    public void Marcar_de_novo_devolve_as_teclas_como_eram()
    {
        _test.Runtime.Apps.Choose([Browser, Chat]);
        var chat = Find("Bate-papo");
        _test.Runtime.Config.Update(config => config
            .ChangeButtons(button => button.Id == chat.Id ? button with { Name = "Amigos", Color = "#e64980", Icon = "heart" } : button)
            with { Pages = [.. config.ChangeButtons(b => b.Id == chat.Id ? null : b).Pages,
                new DeckPage("conversa", "Conversa", [chat with { Name = "Amigos", Color = "#e64980", Icon = "heart" }, chat with { Id = "outra", Name = "Grupo" }])] });
        var before = _test.Runtime.Config.Current;
        var oldId = _test.Runtime.Apps.All.Single(app => app.Name == "Bate-papo").Id;

        _test.Runtime.Apps.Choose([Browser]);
        Assert.Empty(_test.Runtime.Config.Current.Pages[1].Buttons);
        _test.Runtime.Apps.Choose([Browser, Chat with { Target = Chat.Target.ToUpperInvariant() }]);

        Assert.Equal(Look(before), Look(_test.Runtime.Config.Current));
        var newId = _test.Runtime.Apps.All.Single(app => app.Name == "Bate-papo").Id;
        Assert.NotEqual(oldId, newId);
        Assert.Equal(2, _test.Runtime.Config.Current.ButtonsOf(newId).Count());

        static IEnumerable<string> Look(DeckConfig config) => config.Pages.SelectMany(page =>
            page.Buttons.Select(button => $"{page.Name}: {button.Id} {button.Name} {button.Color} {button.Icon}"));
    }

    [Fact]
    public void Botao_excluido_nao_volta_quando_outro_aplicativo_entra_na_lista()
    {
        _test.Runtime.Apps.Choose([Browser]);
        _test.Runtime.Config.Update(config => config.ChangeButtons(button => button.Name == "Navegador" ? null : button));
        _test.Runtime.Apps.Choose([Browser, Chat]);
        Assert.Equal(["Anterior", "Tocar", "Próxima", "Bate-papo", "Testar conexão"], ButtonNames());
    }

    [Fact]
    public async Task Botao_nao_abre_nada_que_nao_esteja_na_lista()
    {
        _test.Runtime.Apps.Choose([Browser, Chat]);
        var removed = Find("Navegador");
        _test.Runtime.Apps.Choose([Chat]);
        // Como se alguém editasse o panel.json à mão, ou o celular mandasse um botão adulterado.
        foreach (var target in new[] { ((AppAction)removed.Action).App, Browser.Target, "cmd.exe", "" })
        {
            var button = removed with { Id = Guid.NewGuid().ToString(), Name = "Intruso", Action = new AppAction(target) };
            _test.Runtime.Config.Update(config => config.ChangeButtons(old => old.Name == "Intruso" ? null : old).AddButtons([button]));
            Assert.Equal(new ActionResult(false, "Este aplicativo não está mais na lista do PC."), await PressAsync("Intruso"));
            Assert.False(StateOf("Intruso").Available);
        }
        Assert.Empty(_test.Desktop.Opened);
    }

    [Fact]
    public void Caminho_do_programa_nao_vai_para_o_arquivo_dos_botoes()
    {
        _test.Runtime.Apps.Choose([Browser, Chat]);
        var buttons = File.ReadAllText(Path.Combine(_test.Folder, "panel.json"));
        Assert.Contains("Navegador", buttons);
        Assert.DoesNotContain("navegador.exe", buttons);
        Assert.DoesNotContain("AppsFolder", buttons);
    }

    [Fact]
    public async Task Lista_icones_e_botoes_sobrevivem_a_reabrir_o_app()
    {
        _test.Runtime.Apps.Choose([Browser, Chat]);
        await using var again = new TestRuntime(_test.Folder);
        Assert.Equal(_test.Runtime.Apps.All, again.Runtime.Apps.All);
        Assert.Equal(FakeMedia.Cover(1), again.Runtime.Apps.IconOf(again.Runtime.Apps.All[0].Id));
        Assert.Contains(again.Runtime.Config.Current.Pages[0].Buttons, button => button.Name == "Bate-papo");
    }

    [Theory]
    [InlineData(AppOpening.BroughtToFront, true, null)]
    [InlineData(AppOpening.NeedsConfirmation, true, "confirmação no PC")]
    [InlineData(AppOpening.StuckBehind, false, "não deixou")]
    [InlineData(AppOpening.NotFound, false, "não encontrou Navegador")]
    [InlineData(AppOpening.Cancelled, false, "recusada no PC")]
    [InlineData(AppOpening.Failed, false, "não conseguiu abrir Navegador")]
    public async Task Resultado_e_explicado_no_celular(AppOpening result, bool ok, string? message)
    {
        _test.Desktop.Result = result;
        _test.Runtime.Apps.Choose([Browser]);
        var answer = await PressAsync("Navegador");
        Assert.Equal(ok, answer.Ok);
        if (message is null) Assert.Null(answer.Message);
        else Assert.Contains(message, answer.Message);
    }

    [Fact]
    public async Task Situacao_dos_aplicativos_so_e_vista_enquanto_ha_celular_conectado()
    {
        var desktop = new FakeDesktop();
        var apps = new AllowedApps(Directory.CreateDirectory(Path.Combine(_test.Folder, "outra")).FullName, NullLogger<AllowedApps>.Instance);
        apps.Choose([Browser, Chat]);
        var isWatched = false;
        var open = new OpenApps(apps, desktop, NullLogger<OpenApps>.Instance);
        await using var watch = new PanelWatch(() => isWatched, TimeSpan.FromMilliseconds(20), open.Refresh, NullLogger<PanelWatch>.Instance);
        var changes = 0;
        open.Changed += () => changes++;
        await desktop.OpenAsync(apps.All[0], CancellationToken.None);
        watch.Start();

        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(0, desktop.Looks);

        isWatched = true;
        await UntilAsync(() => open.IsOpen(apps.All[0].Id));
        Assert.False(open.IsOpen(apps.All[1].Id));

        desktop.Fails = true; // uma falha passageira mantém o que se sabia
        var looks = desktop.Looks;
        await UntilAsync(() => desktop.Looks > looks + 2);
        Assert.True(open.IsOpen(apps.All[0].Id));

        desktop.Fails = false;
        desktop.Close(Browser.Target);
        await UntilAsync(() => !open.IsOpen(apps.All[0].Id));
        Assert.Equal(2, changes);
    }

    private IEnumerable<string> ButtonNames() => _test.Runtime.Config.Current.Pages[0].Buttons.Select(button => button.Name);

    private DeckButton Find(string name) => _test.Runtime.Config.Current.Pages[0].Buttons.Single(button => button.Name == name);

    private ButtonState StateOf(string name) => _test.Runtime.Live.Buttons[Find(name).Id];

    private Task<ActionResult> PressAsync(string name) => _test.Runtime.Actions.PressAsync(
        Find(name).Id, new Press(new PairedDevice("id", "Celular", "", default, default)), CancellationToken.None);

    private static async Task UntilAsync(Func<bool> check)
    {
        for (var i = 0; i < 200; i++)
        {
            if (check()) return;
            await Task.Delay(25);
        }
        Assert.Fail("Tempo esgotado.");
    }
}
