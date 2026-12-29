using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Security;
using MeuDeck.DevHost;

namespace MeuDeck.Tests;

public sealed class ObsTests : IAsyncLifetime
{
    private readonly FakeObs _obs = new();
    private readonly TestRuntime _test = new();

    private ObsStudio Studio => _test.Runtime.Obs;

    public async ValueTask InitializeAsync()
    {
        await _obs.OpenAsync();
        _test.ObsSettings = new ObsSettings.Ready(_obs.Port, "segredo");
        Studio.Reconnect();
        await UntilAsync(() => SceneNames().Length == 3);
    }

    public async ValueTask DisposeAsync()
    {
        await _test.DisposeAsync();
        await _obs.DisposeAsync();
    }

    [Fact]
    public void Cada_cena_ganha_um_botao_na_ordem_do_obs_e_antes_do_de_teste()
    {
        Assert.Equal(
            ["Anterior", "Tocar", "Próxima", "Início", "Jogo", "Câmera", "Testar conexão"],
            _test.Runtime.Config.Current.Pages[0].Buttons.Select(button => button.Name));
    }

    /// <summary>O OBS pode mostrar um aviso na tela a cada conexão: ficar reconectando incomodaria.</summary>
    [Fact]
    public void Enquanto_o_obs_termina_de_abrir_espera_na_mesma_conexao() => Assert.Equal(1, _obs.Connections);

    [Fact]
    public async Task Tocar_no_botao_troca_a_cena_e_o_destaque_acompanha()
    {
        Assert.Equal("Início", ActiveButton());
        Assert.True((await PressAsync("Jogo")).Ok);
        Assert.Equal("Jogo", _obs.ActiveScene);
        await UntilAsync(() => ActiveButton() == "Jogo");

        await _obs.SwitchAsync("Câmera");
        await UntilAsync(() => ActiveButton() == "Câmera");
    }

    [Fact]
    public async Task Fechar_o_obs_apaga_as_cenas_e_reabrir_reconecta_sozinho()
    {
        await _obs.CloseAsync();
        await UntilAsync(() => Studio.State.Status == ObsStatus.Closed);
        Assert.Null(ActiveButton());
        Assert.Equal("O OBS está fechado no PC.", (await PressAsync("Jogo")).Message);

        await _obs.OpenAsync();
        await UntilAsync(() => ActiveButton() == "Início");
        Assert.Equal(3, SceneNames().Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Renomear_no_obs_mantem_o_mesmo_botao(bool reportsIds)
    {
        await using var obs = new FakeObs(reportsIds: reportsIds);
        await obs.OpenAsync();
        await using var test = new TestRuntime { ObsSettings = new ObsSettings.Ready(obs.Port, "segredo") };
        test.Runtime.Obs.Reconnect();
        await UntilAsync(() => SceneNames(test).Length == 3);
        var id = FindScene(test, "Jogo")!.Id;

        await obs.RenameAsync("Jogo", "Partida");

        await UntilAsync(() => FindScene(test, "Partida") is not null);
        Assert.Equal(id, FindScene(test, "Partida")!.Id);
        Assert.Equal(["Início", "Partida", "Câmera"], SceneNames(test));
    }

    [Fact]
    public async Task Nome_escolhido_pela_pessoa_nao_muda_quando_a_cena_e_renomeada()
    {
        ReplaceButton("Jogo", button => button with { Name = "Meu jogo" });
        await _obs.RenameAsync("Jogo", "Partida");
        await UntilAsync(() => Action("Meu jogo").Scene == "Partida");
        Assert.True((await PressAsync("Meu jogo")).Ok);
        Assert.Equal("Partida", _obs.ActiveScene);
    }

    [Fact]
    public async Task Cena_nova_ganha_botao_mas_botao_excluido_nao_volta()
    {
        _test.Runtime.Config.Update(config => config with
        {
            Pages = [config.Pages[0] with { Buttons = [.. config.Pages[0].Buttons.Where(button => button.Name != "Jogo")] }],
        });

        await _obs.SetScenesAsync("Início", "Jogo", "Câmera", "Intervalo");

        await UntilAsync(() => FindScene(_test, "Intervalo") is not null);
        Assert.Equal(["Início", "Câmera", "Intervalo"], SceneNames());
    }

    [Fact]
    public async Task Cena_que_saiu_do_obs_mantem_o_botao_em_repouso_e_explica()
    {
        await _obs.SetScenesAsync("Início", "Câmera");
        await UntilAsync(() => Studio.State.Scenes.Count == 2);
        Assert.False(StateOf("Jogo").Available);
        Assert.Contains("não está no OBS", (await PressAsync("Jogo")).Message);
    }

    [Fact]
    public async Task Cena_apagada_e_recriada_no_obs_volta_para_o_mesmo_botao()
    {
        var id = FindScene(_test, "Jogo")!.Id;
        await _obs.SetScenesAsync("Início", "Câmera");
        await UntilAsync(() => Studio.State.Scenes.Count == 2);
        await _obs.SetScenesAsync("Início", "Câmera", "Jogo");
        await UntilAsync(() => Studio.State.Scenes.Count == 3);

        await _obs.RenameAsync("Jogo", "Partida");
        await UntilAsync(() => FindScene(_test, "Partida") is not null);
        Assert.Equal(id, FindScene(_test, "Partida")!.Id);
        Assert.Equal(3, SceneNames().Length);
    }

    [Fact]
    public async Task Sem_conseguir_gravar_as_cenas_que_ja_tem_botao_continuam_funcionando()
    {
        var obstacle = Directory.CreateDirectory(Path.Combine(_test.Folder, "config.json.tmp"));
        await _obs.SetScenesAsync("Início", "Jogo", "Câmera", "Intervalo");
        await UntilAsync(() => Studio.State.Scenes.Count == 4);
        Assert.True((await PressAsync("Jogo")).Ok);
        await UntilAsync(() => ActiveButton() == "Jogo");

        obstacle.Delete();
        await _obs.SwitchAsync("Câmera");
        await UntilAsync(() => FindScene(_test, "Intervalo") is not null);
    }

    [Fact]
    public async Task Mensagem_inesperada_do_obs_nao_impede_a_reconexao()
    {
        var disconnected = new TaskCompletionSource();
        Studio.StateChanged += () =>
        {
            if (Studio.State.Status == ObsStatus.Closed) disconnected.TrySetResult();
        };
        await _obs.SendNonsenseAsync();
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await UntilAsync(() => ActiveButton() == "Início");
    }

    [Fact]
    public async Task Atualizar_o_obs_para_uma_versao_com_identificadores_nao_duplica_botoes()
    {
        await using var obs = new FakeObs(reportsIds: false);
        await obs.OpenAsync();
        await using var test = new TestRuntime { ObsSettings = new ObsSettings.Ready(obs.Port, "segredo") };
        test.Runtime.Obs.Reconnect();
        await UntilAsync(() => SceneNames(test).Length == 3);

        await obs.CloseAsync();
        obs.ReportsIds = true;
        await obs.OpenAsync();
        test.Runtime.Obs.Reconnect();

        await UntilAsync(() => ((ObsSceneAction)FindScene(test, "Jogo")!.Action).SceneId is not null);
        Assert.Equal(["Início", "Jogo", "Câmera"], SceneNames(test));
    }

    [Fact]
    public async Task Senha_errada_e_informada_e_a_correta_reconecta_na_hora()
    {
        _test.Runtime.ObsConfiguration.SetManual(new ObsSettings.Ready(_obs.Port, "errada"));
        await UntilAsync(() => Studio.State.Status == ObsStatus.WrongPassword);
        // Cada recusa pode virar um aviso do OBS na tela: não insiste a cada tentativa.
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(1, _obs.RefusedPasswords);

        _test.Runtime.ObsConfiguration.SetManual(new ObsSettings.Ready(_obs.Port, "segredo"));
        await UntilAsync(() => Studio.State.Status == ObsStatus.Connected);
        var saved = File.ReadAllText(Path.Combine(_test.Folder, "security.json"));
        Assert.DoesNotContain("segredo", saved);
        Assert.DoesNotContain(Convert.ToBase64String("segredo"u8), saved);

        _test.Runtime.ObsConfiguration.SetManual(null);
        Assert.Null(_test.Runtime.ObsConfiguration.Manual);
    }

    private string? ActiveButton() =>
        _test.Runtime.Config.Current.Pages[0].Buttons
            .Where(button => button.Action is ObsSceneAction)
            .SingleOrDefault(button => StateOf(button.Name).Active == true)?.Name;

    private ButtonState StateOf(string name) => _test.Runtime.Live.Buttons[FindScene(_test, name)!.Id];

    private ObsSceneAction Action(string name) => (ObsSceneAction)FindScene(_test, name)!.Action;

    private Task<ActionResult> PressAsync(string name) => _test.Runtime.Actions.PressAsync(
        FindScene(_test, name)!.Id, new PairedDevice("id", "Celular", "", default, default), CancellationToken.None);

    private void ReplaceButton(string name, Func<DeckButton, DeckButton> change) => _test.Runtime.Config.Update(config => config with
    {
        Pages = [config.Pages[0] with { Buttons = [.. config.Pages[0].Buttons.Select(b => b.Name == name ? change(b) : b)] }],
    });

    private string[] SceneNames() => SceneNames(_test);

    private static string[] SceneNames(TestRuntime test) =>
        [.. test.Runtime.Config.Current.Pages[0].Buttons.Where(button => button.Action is ObsSceneAction).Select(button => button.Name)];

    private static DeckButton? FindScene(TestRuntime test, string name) =>
        test.Runtime.Config.Current.Pages[0].Buttons.FirstOrDefault(button => button.Action is ObsSceneAction && button.Name == name);

    private static async Task UntilAsync(Func<bool> check)
    {
        for (var i = 0; i < 400; i++)
        {
            if (check()) return;
            await Task.Delay(25);
        }
        Assert.Fail("Tempo esgotado.");
    }
}
