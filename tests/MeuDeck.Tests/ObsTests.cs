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
    public async Task Destaque_muda_quando_a_transicao_comeca_e_nao_quando_termina()
    {
        _obs.Transition = TimeSpan.FromSeconds(30);
        Assert.True((await PressAsync("Jogo")).Ok);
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
    public async Task Cena_apagada_no_obs_sai_do_painel()
    {
        await _obs.SetScenesAsync("Início", "Câmera");
        await UntilAsync(() => SceneNames().Length == 2);
        Assert.Equal(["Início", "Câmera"], SceneNames());
        Assert.NotNull(_test.Runtime.Config.Current.FindButton("spotify-next"));
    }

    [Fact]
    public async Task Avisos_frequentes_de_outro_plugin_nao_seguram_a_tecla_da_cena_apagada()
    {
        await _obs.SetScenesAsync("Início", "Câmera");
        await UntilAsync(() =>
        {
            _ = _obs.SendPluginEventAsync();
            return SceneNames().Length == 2;
        });
    }

    [Fact]
    public async Task Cena_apagada_com_o_meudeck_fechado_tambem_sai()
    {
        await UntilAsync(() => Action("Jogo").Collection == "Principal");
        var folder = Directory.CreateDirectory(Path.Combine(_test.Folder, "ao-reabrir")).FullName;
        File.Copy(Path.Combine(_test.Folder, "panel.json"), Path.Combine(folder, "panel.json"));
        await _obs.SetScenesAsync("Início", "Câmera");
        await _obs.OpenCollectionAsync("Outra", "Bônus"); // com duas coleções, a cena que falta poderia ser da outra
        await _obs.OpenCollectionAsync("Principal");

        await using var again = new TestRuntime(folder) { ObsSettings = _test.ObsSettings };
        again.Runtime.Obs.Reconnect();
        await UntilAsync(() => SceneNames(again).Length == 2);
        Assert.Equal(["Início", "Câmera"], SceneNames(again));
    }

    /// <summary>Quem vem de uma versão que não guardava a coleção pode ter teclas de cenas já apagadas.</summary>
    [Fact]
    public async Task Tecla_antiga_sem_colecao_sai_se_o_obs_so_tem_uma()
    {
        AddOldButton();
        await _obs.SwitchAsync("Câmera");
        await UntilAsync(() => FindScene(_test, "Antiga") is null);
        Assert.Equal(["Início", "Jogo", "Câmera"], SceneNames());
    }

    [Fact]
    public async Task Tecla_antiga_sem_colecao_fica_se_a_cena_puder_ser_de_outra()
    {
        await _obs.OpenCollectionAsync("Outra", "Bônus");
        await UntilAsync(() => FindScene(_test, "Bônus") is not null);
        AddOldButton();
        await _obs.SetScenesAsync("Bônus", "Extra");
        await SettleAsync();
        Assert.NotNull(FindScene(_test, "Antiga"));
    }

    private void AddOldButton() => _test.Runtime.Config.Update(config => config.AddButtons(
        [new DeckButton("antiga", "Antiga", "scene", "#7048e8", new ObsSceneAction("Antiga", "id-antigo"))]));

    [Fact]
    public async Task Trocar_de_colecao_de_cenas_nao_tira_nenhuma_tecla()
    {
        await _obs.OpenCollectionAsync("Outra", "Bônus");
        await UntilAsync(() => FindScene(_test, "Bônus") is not null);
        await SettleAsync();
        Assert.Equal(["Início", "Jogo", "Câmera", "Bônus"], SceneNames());
        Assert.False(StateOf("Jogo").Available);
        Assert.Contains("não está no OBS", (await PressAsync("Jogo")).Message);

        // Agora sim: apagada enquanto a coleção dela estava aberta.
        await _obs.SetScenesAsync("Bônus", "Extra");
        await _obs.SetScenesAsync("Extra");
        await UntilAsync(() => FindScene(_test, "Bônus") is null);

        await _obs.OpenCollectionAsync("Principal");
        await UntilAsync(() => StateOf("Jogo").Available);
        await SettleAsync();
        Assert.Equal(["Início", "Jogo", "Câmera", "Extra"], SceneNames());
    }

    [Fact]
    public async Task Obs_fechando_nao_tira_nenhuma_tecla()
    {
        await _obs.StartClosingAsync();
        await UntilAsync(() => Studio.State.Scenes.Count == 1);
        await SettleAsync();
        await _obs.CloseAsync();
        await UntilAsync(() => Studio.State.Status == ObsStatus.Closed);
        Assert.Equal(3, SceneNames().Length);
    }

    [Fact]
    public async Task Desfazer_no_obs_devolve_a_mesma_tecla_ao_mesmo_lugar()
    {
        ReplaceButton("Jogo", button => button with { Name = "Partida", Color = "#ff0000" });
        var before = _test.Runtime.Config.Current.Pages[0].Buttons.Select(button => (button.Id, button.Name, button.Color)).ToList();

        await _obs.DeleteAsync("Jogo");
        await UntilAsync(() => FindScene(_test, "Partida") is null);
        await _obs.UndoDeleteAsync("Jogo");
        await UntilAsync(() => FindScene(_test, "Partida") is not null);

        Assert.Equal(before, _test.Runtime.Config.Current.Pages[0].Buttons.Select(button => (button.Id, button.Name, button.Color)));
        await UntilAsync(() => ActiveButton() == "Partida"); // apesar do aviso errado do OBS
    }

    [Fact]
    public async Task Cena_apagada_e_recriada_no_obs_volta_para_o_mesmo_botao()
    {
        var id = FindScene(_test, "Jogo")!.Id;
        await _obs.SetScenesAsync("Início", "Câmera");
        await UntilAsync(() => FindScene(_test, "Jogo") is null);
        await _obs.SetScenesAsync("Início", "Câmera", "Jogo");
        await UntilAsync(() => FindScene(_test, "Jogo") is not null);

        await _obs.RenameAsync("Jogo", "Partida");
        await UntilAsync(() => FindScene(_test, "Partida") is not null);
        Assert.Equal(id, FindScene(_test, "Partida")!.Id);
        Assert.Equal(3, SceneNames().Length);
    }

    /// <summary>A cena voltou, mas a tecla dela já faz outra coisa: não pode ser duplicada.</summary>
    [Fact]
    public async Task Tecla_que_mudou_de_acao_nao_e_trazida_de_volta_pela_cena()
    {
        await _obs.SetScenesAsync("Início", "Câmera");
        await UntilAsync(() => FindScene(_test, "Jogo") is null);
        await _obs.SetScenesAsync("Início", "Câmera", "Jogo");
        await UntilAsync(() => FindScene(_test, "Jogo") is not null);
        ReplaceButton("Jogo", button => button with { Action = new TestAction() });

        await _obs.SetScenesAsync("Início", "Câmera");
        await UntilAsync(() => Studio.State.Scenes.Count == 2);
        await _obs.SetScenesAsync("Início", "Câmera", "Jogo");
        await UntilAsync(() => FindScene(_test, "Jogo") is not null);

        var ids = _test.Runtime.Config.Current.Pages[0].Buttons.Select(button => button.Id).ToList();
        Assert.Equal(ids.Distinct(), ids);
    }

    [Fact]
    public async Task Sem_conseguir_gravar_as_cenas_que_ja_tem_botao_continuam_funcionando()
    {
        var obstacle = Directory.CreateDirectory(Path.Combine(_test.Folder, "panel.json.tmp"));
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

    /// <summary>Uma cópia antiga traz as cenas daquele dia. Com o OBS aberto, o painel volta a combinar com ele.</summary>
    [Fact]
    public async Task Restaurar_uma_copia_acerta_as_cenas_com_o_obs_de_agora()
    {
        var copy = _test.Runtime.Copies.TakeCopy();
        await _obs.DeleteAsync("Câmera");
        await _obs.SetScenesAsync("Início", "Jogo", "Intervalo");
        string[] current = ["Início", "Jogo", "Intervalo"];
        await UntilAsync(() => SceneNames().SequenceEqual(current));

        List<string> seen = [];
        _test.Runtime.Config.Changed += config => seen.Add(string.Join(", ", config.Pages[0].Buttons.Where(b => b.Action is ObsSceneAction).Select(b => b.Name)));
        _test.Runtime.Restore(copy);
        await UntilAsync(() => SceneNames().SequenceEqual(current));
        Assert.Equal("Início, Jogo, Câmera", seen[0]); // a cópia entrou inteira, e só depois veio o acerto
        Assert.Equal("Início", ActiveButton());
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

    /// <summary>A cena em destaque, ou nulo. No instante de uma troca, dá para ver a antiga e a nova: vêm as duas.</summary>
    private string? ActiveButton()
    {
        var states = _test.Runtime.Live.Buttons;
        var active = _test.Runtime.Config.Current.Pages[0].Buttons
            .Where(button => button.Action is ObsSceneAction && states.TryGetValue(button.Id, out var state) && state.Active == true)
            .Select(button => button.Name).ToList();
        return active.Count == 0 ? null : string.Join(" e ", active);
    }

    private ButtonState StateOf(string name) => _test.Runtime.Live.Buttons[FindScene(_test, name)!.Id];

    private ObsSceneAction Action(string name) => (ObsSceneAction)FindScene(_test, name)!.Action;

    private Task<ActionResult> PressAsync(string name) => _test.Runtime.Actions.PressAsync(
        FindScene(_test, name)!.Id, new Press(new PairedDevice("id", "Celular", "", default, default)), CancellationToken.None);

    private void ReplaceButton(string name, Func<DeckButton, DeckButton> change) => _test.Runtime.Config.Update(config => config with
    {
        Pages = [config.Pages[0] with { Buttons = [.. config.Pages[0].Buttons.Select(b => b.Name == name ? change(b) : b)] }],
    });

    private string[] SceneNames() => SceneNames(_test);

    private static string[] SceneNames(TestRuntime test) =>
        [.. test.Runtime.Config.Current.Pages[0].Buttons.Where(button => button.Action is ObsSceneAction).Select(button => button.Name)];

    private static DeckButton? FindScene(TestRuntime test, string name) =>
        test.Runtime.Config.Current.Pages[0].Buttons.FirstOrDefault(button => button.Action is ObsSceneAction && button.Name == name);

    /// <summary>Tempo de sobra para o MeuDeck conferir as cenas e tirar as que faltam, se fosse o caso.</summary>
    private static Task SettleAsync() => Task.Delay(400, TestContext.Current.CancellationToken);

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
