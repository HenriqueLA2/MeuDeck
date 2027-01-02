using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Editing;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Security;
using MeuDeck.DevHost;

namespace MeuDeck.Tests;

/// <summary>Live, gravação e microfone, com um OBS de mentira que imita o que o de verdade respondeu.</summary>
public sealed class ObsControlTests : IAsyncLifetime
{
    private const string Microphone = "Mic/Aux";
    private const string Desktop = "Áudio do desktop";
    private const string Game = "Captura de jogo";
    private const string Alerts = "Alertas";
    private const string Webcam = "Webcam";

    private readonly FakeObs _obs = new();
    private readonly TestRuntime _test = new();

    private ObsStudio Studio => _test.Runtime.Obs;

    public async ValueTask InitializeAsync()
    {
        await _obs.OpenAsync();
        _test.ObsSettings = new ObsSettings.Ready(_obs.Port, "segredo");
        Studio.Reconnect();
        await UntilAsync(() => Studio.State.Status == ObsStatus.Connected);
    }

    public async ValueTask DisposeAsync()
    {
        await _test.DisposeAsync();
        await _obs.DisposeAsync();
    }

    [Fact]
    public async Task Live_so_comeca_e_so_encerra_com_um_segundo_toque()
    {
        var key = Create("obs-stream");
        Assert.Equal((true, false), (StateOf(key).Available, StateOf(key).Active));
        var first = await PressAsync(key);
        Assert.Equal((false, true, "Toque de novo para começar a live."), (first.Ok, first.NeedsConfirmation, first.Message));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(_obs.IsStreaming);

        Assert.True((await PressAsync(key, isConfirmed: true)).Ok);
        Assert.True(_obs.IsStreaming);
        Assert.Equal((true, null), (StateOf(key).Active, StateOf(key).Name));
        Assert.InRange(StateOf(key).Elapsed!.Value, 0, 5000);

        Assert.Equal((true, "Toque de novo para encerrar a live."), ((await PressAsync(key)).NeedsConfirmation, (await PressAsync(key)).Message));
        Assert.True(_obs.IsStreaming);
        Assert.True((await PressAsync(key, isConfirmed: true)).Ok);
        await UntilAsync(() => !_obs.IsStreaming && StateOf(key).Active == false);
        Assert.Null(StateOf(key).Elapsed);
    }

    [Fact]
    public async Task Gravar_comeca_com_um_toque_e_encerra_com_dois()
    {
        var key = Create("obs-recording");
        Assert.True((await PressAsync(key)).Ok);
        Assert.True(_obs.IsRecording);
        Assert.True((await PressAsync(key)).NeedsConfirmation);
        Assert.True(_obs.IsRecording);
        var result = await PressAsync(key, isConfirmed: true);
        Assert.Equal((true, "Gravação salva no PC."), (result.Ok, result.Message));
        await UntilAsync(() => !_obs.IsRecording && StateOf(key).Active == false);
        Assert.False(_obs.IsStreaming);
    }

    [Fact]
    public async Task Live_que_nao_conecta_e_explicada_e_a_tecla_volta_ao_que_era()
    {
        _obs.StreamFails = true;
        var key = Create("obs-stream");
        var result = await PressAsync(key, isConfirmed: true);
        Assert.False(result.Ok);
        Assert.Contains("não conseguiu começar a live", result.Message);
        Assert.Equal(new ButtonState { Active = false }, StateOf(key));
    }

    [Fact]
    public async Task Enquanto_conecta_a_tecla_mostra_e_um_novo_toque_nao_atrapalha()
    {
        _obs.ConnectTime = TimeSpan.FromMilliseconds(600);
        var key = Create("obs-stream");
        var starting = PressAsync(key, isConfirmed: true);
        await UntilAsync(() => StateOf(key).Busy == true);
        Assert.Equal("Começando", StateOf(key).Name);
        Assert.Contains("ainda está começando", (await PressAsync(key, isConfirmed: true)).Message);
        Assert.True((await starting).Ok);

        Assert.True((await PressAsync(key, isConfirmed: true)).Ok);
        await UntilAsync(() => StateOf(key).Name == "Encerrando");
        Assert.Contains("já está encerrando", (await PressAsync(key, isConfirmed: true)).Message);
        await UntilAsync(() => StateOf(key).Active == false);
    }

    /// <summary>O OBS de verdade faz isto com menos de 50 MB livres: avisa só na tela do PC.</summary>
    [Theory]
    [InlineData("obs-recording", "ainda não começou a gravação")]
    [InlineData("obs-stream", "ainda não começou a live")]
    public async Task O_que_o_OBS_nem_tenta_comecar_e_dito_ao_celular(string offer, string message)
    {
        _obs.NeverStarts = true;
        var key = Create(offer);
        var result = await PressAsync(key, isConfirmed: true);
        Assert.False(result.Ok);
        Assert.Contains(message, result.Message);
        Assert.Equal(new ButtonState { Active = false }, StateOf(key));
    }

    /// <summary>Um site de lives lento passa do tempo que o celular espera. Isso não é uma falha.</summary>
    [Fact]
    public async Task Conexao_demorada_nao_vira_erro()
    {
        _obs.ConnectTime = TimeSpan.FromSeconds(5.5);
        var key = Create("obs-stream");
        var result = await PressAsync(key, isConfirmed: true);
        Assert.True(result.Ok);
        Assert.Contains("ainda está começando a live", result.Message);
        await UntilAsync(() => StateOf(key).Active == true);
    }

    [Fact]
    public async Task O_que_acontece_no_pc_aparece_no_painel_mesmo_sem_uma_tecla()
    {
        await _obs.StartOutputAsync("Stream");
        await _obs.StartOutputAsync("Record");
        await UntilAsync(() => _test.Runtime.Live.Obs is { Stream.IsRunning: true, Recording.IsRunning: true });
        await _obs.DropStreamAsync();
        await UntilAsync(() => _test.Runtime.Live.Obs.Stream.IsReconnecting);
        await _obs.PauseRecordingAsync();
        await UntilAsync(() => _test.Runtime.Live.Obs.Recording.IsPaused);

        var (live, recording) = (Create("obs-stream"), Create("obs-recording"));
        Assert.Equal((true, "Reconectando", null), (StateOf(live).Active, StateOf(live).Name, StateOf(live).Elapsed));
        Assert.Equal((true, "Pausada", null), (StateOf(recording).Active, StateOf(recording).Name, StateOf(recording).Elapsed));
        var paused = _test.Runtime.Live.Obs.Recording.Elapsed;
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(paused, _test.Runtime.Live.Obs.Recording.Elapsed);
    }

    /// <summary>O MeuDeck pode abrir no meio de uma live.</summary>
    [Fact]
    public async Task Ao_conectar_ja_sabe_ha_quanto_tempo_esta_no_ar()
    {
        await _obs.StartOutputAsync("Stream");
        await Task.Delay(700, TestContext.Current.CancellationToken);
        await using var late = new TestRuntime { ObsSettings = new ObsSettings.Ready(_obs.Port, "segredo") };
        late.Runtime.Obs.Reconnect();
        await UntilAsync(() => late.Runtime.Live.Obs.Stream.IsRunning);
        Assert.InRange(late.Runtime.Live.Obs.Stream.Elapsed, 650, 5000);
    }

    [Fact]
    public async Task Tecla_do_microfone_silencia_e_diz_que_esta_mudo()
    {
        var offer = Offers().Single(candidate => candidate.Label == "Silenciar Mic/Aux");
        Assert.Equal(("Microfone", "mic"), (offer.Name, offer.Icon));
        var key = Create(offer.Key, offer.Name, offer.Icon);
        Assert.Equal(new ButtonState { Open = true }, StateOf(key));
        Assert.True((await PressAsync(key)).Ok);
        Assert.True(_obs.IsMuted(Microphone));
        await UntilAsync(() => StateOf(key).Open == false);
        Assert.Equal(("Microfone (mudo)", "mic-off"), (StateOf(key).Name, StateOf(key).Icon));
        Assert.True((await PressAsync(key)).Ok);
        Assert.False(_obs.IsMuted(Microphone));
        await UntilAsync(() => StateOf(key).Open == true);

        await _obs.MuteAsync(Microphone, isMuted: true); // alguém clicou no OBS
        await UntilAsync(() => StateOf(key).Open == false);
    }

    [Fact]
    public async Task So_oferece_o_que_tem_som_com_o_microfone_primeiro()
    {
        Assert.Equal(
            ["Começar ou encerrar a live", "Começar ou encerrar a gravação", "Silenciar Mic/Aux", "Silenciar Áudio do desktop", "Silenciar Webcam"],
            Offers().Select(offer => offer.Label));

        await _obs.CloseAsync();
        await UntilAsync(() => Studio.State.Status == ObsStatus.Closed);
        Assert.Equal(2, Offers().Count);
        Assert.Contains("Abra o OBS", Group.Note);
    }

    /// <summary>
    /// O OBS aceita silenciar estas fontes e responde que deu certo. Mas, de fábrica, o som delas vai para o "Áudio do
    /// desktop", junto com o do resto do PC.
    /// </summary>
    [Fact]
    public async Task Fonte_sem_som_separado_nao_e_oferecida_e_a_lista_diz_o_que_marcar()
    {
        Assert.DoesNotContain(Offers(), offer => offer.Label.Contains(Game) || offer.Label.Contains(Alerts));
        Assert.EndsWith("marque Captura de áudio ou Controlar áudio via OBS.", Group.Note);

        await SeparateAsync(Game, "capture_audio");
        Assert.EndsWith("marque Controlar áudio via OBS.", Group.Note);
        await SeparateAsync(Alerts, "reroute_audio");
        Assert.Null(Group.Note);
    }

    [Fact]
    public async Task Tecla_de_uma_fonte_sem_som_explica_e_acende_quando_a_opcao_e_marcada()
    {
        var key = Create((await SeparateAsync(Game, "capture_audio")).Key);
        Assert.Equal(new ButtonState { Open = true }, StateOf(key));

        await _obs.ChangeSettingAsync(Game, "capture_audio", false);
        await UntilAsync(() => StateOf(key) == new ButtonState { Available = false });
        var result = await PressAsync(key);
        Assert.Equal(
            (false, "O som de \"Captura de jogo\" não está separado no OBS. Nas propriedades dela, marque Captura de áudio."),
            (result.Ok, result.Message));
        Assert.False(_obs.IsMuted(Game));
        Assert.Contains("marque Captura de áudio", Describe(key).Note);

        await _obs.ChangeSettingAsync(Game, "capture_audio", true);
        await UntilAsync(() => StateOf(key).Open == true);
    }

    [Fact]
    public async Task Versao_antiga_que_nao_avisa_a_mudanca_e_perguntada_no_toque()
    {
        var key = Create((await SeparateAsync(Alerts, "reroute_audio")).Key);
        await _obs.ChangeSettingAsync(Alerts, "reroute_audio", false);
        await UntilAsync(() => StateOf(key).Available == false);

        _obs.ReportsSettings = false;
        await _obs.ChangeSettingAsync(Alerts, "reroute_audio", true);
        var result = await PressAsync(key);
        Assert.Equal((true, null), (result.Ok, result.Message));
        Assert.True(_obs.IsMuted(Alerts));
        await UntilAsync(() => StateOf(key).Open == false);
    }

    [Fact]
    public async Task Silenciar_um_jogo_avisa_se_o_audio_do_desktop_continua()
    {
        var offer = await SeparateAsync(Game, "capture_audio");
        Assert.Contains("também sai por \"Áudio do desktop\"", offer.Note);
        var key = Create(offer.Key);
        var result = await PressAsync(key);
        Assert.Equal(
            (true, "\"Captura de jogo\" ficou sem som, mas \"Áudio do desktop\" ainda traz o do PC inteiro."), (result.Ok, result.Message));
        Assert.True(_obs.IsMuted(Game));
        await UntilAsync(() => StateOf(key).Open == false);
        Assert.Null((await PressAsync(key)).Message); // voltar a ter som não pede explicação
        await UntilAsync(() => StateOf(key).Open == true);

        await _obs.MuteAsync(Desktop, isMuted: true);
        await UntilAsync(() => Describe(key).Note is null);
        Assert.Null((await PressAsync(key)).Message);
        Assert.True(_obs.IsMuted(Game));
    }

    /// <summary>Nada nas configurações de uma webcam diz se ela tem microfone: só escutando.</summary>
    [Fact]
    public async Task Webcam_sem_microfone_e_percebida_ao_silenciar()
    {
        var offer = Offers().Single(candidate => candidate.Label == "Silenciar Webcam");
        Assert.Contains("sem microfone", offer.Note);
        var key = Create(offer.Key);

        // Dois celulares ao mesmo tempo também recebem a resposta certa.
        foreach (var result in await Task.WhenAll(PressAsync(key), PressAsync(key)))
            Assert.Equal((true, "\"Webcam\" não manda som para o OBS: não há o que silenciar."), (result.Ok, result.Message));
        await UntilAsync(() => !_obs.IsMeasuring);

        _obs.WebcamHasMicrophone = true;
        _obs.SoundDelay = TimeSpan.FromMilliseconds(450);
        Assert.Null(await MuteAgainAsync());
        _obs.WebcamHasMicrophone = false;
        _obs.OffAir.Add(Webcam); // fora do ar, não dá para saber
        Assert.Null(await MuteAgainAsync());
        await UntilAsync(() => !_obs.IsMeasuring);

        async Task<string?> MuteAgainAsync()
        {
            await UntilAsync(() => StateOf(key).Open == false);
            Assert.Null((await PressAsync(key)).Message);
            await UntilAsync(() => StateOf(key).Open == true);
            return (await PressAsync(key)).Message;
        }
    }

    [Fact]
    public async Task Obs_que_fecha_enquanto_a_webcam_e_escutada_nao_vira_erro()
    {
        var key = Create(Offers().Single(candidate => candidate.Label == "Silenciar Webcam").Key);
        var pressing = PressAsync(key);
        await UntilAsync(() => _obs.IsMeasuring);
        await _obs.CloseAsync();
        Assert.Equal((true, null), ((await pressing).Ok, (await pressing).Message));
    }

    /// <summary>Um relógio ou um placar muda a cada segundo, durante a live inteira.</summary>
    [Fact]
    public async Task Mudanca_que_nao_tem_a_ver_com_o_som_nao_faz_perguntar_tudo_de_novo()
    {
        var before = _obs.InputReadings;
        for (var i = 0; i < 20; i++) await _obs.ChangeSettingAsync(Alerts, "url", $"https://exemplo.com/{i}");
        await _obs.ChangeSettingAsync("Logotipo", "file", "logotipo.png");
        await SeparateAsync(Game, "capture_audio");
        Assert.Equal(before + 1, _obs.InputReadings);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Microfone_renomeado_no_obs_continua_na_tecla_se_a_versao_informa_o_identificador(bool reportsIds, bool isFound)
    {
        _obs.ReportsIds = reportsIds;
        Studio.Reconnect();
        await UntilAsync(() => Studio.State.Inputs.Any(input => input.Id is not null == reportsIds));
        var key = Create(Offers().Single(offer => offer.Icon == "mic").Key);
        await _obs.RenameInputAsync(Microphone, "Minha voz");
        await UntilAsync(() => Studio.State.Inputs.Any(input => input.Name == "Minha voz"));
        Assert.Equal(isFound, StateOf(key).Available);
        if (!isFound) Assert.Contains("não está no OBS agora", (await PressAsync(key)).Message);
    }

    [Fact]
    public async Task Com_o_obs_fechado_as_teclas_ficam_em_repouso_e_explicam()
    {
        string[] keys = [Create("obs-stream"), Create("obs-recording"), Create(Offers().Single(offer => offer.Icon == "mic").Key)];
        await _obs.StartOutputAsync("Stream");
        await UntilAsync(() => Studio.State.Stream.IsRunning);
        await _obs.CloseAsync();
        await UntilAsync(() => Studio.State.Status == ObsStatus.Closed);
        Assert.False(_test.Runtime.Live.Obs.Stream.IsRunning);
        foreach (var key in keys)
        {
            Assert.Equal(new ButtonState { Available = false }, StateOf(key));
            Assert.Equal("O OBS está fechado no PC.", (await PressAsync(key, isConfirmed: true)).Message);
        }
    }

    [Fact]
    public async Task Obs_que_nao_conhece_os_pedidos_novos_continua_com_as_cenas()
    {
        _obs.OnlyKnowsScenes = true;
        Studio.Reconnect();
        await UntilAsync(() => Studio.State is { Status: ObsStatus.Connected, Inputs.Count: 0 });
        Assert.Equal(3, Studio.State.Scenes.Count);
        var result = await PressAsync(Create("obs-recording"));
        Assert.Equal((false, "O OBS não aceitou. Tente de novo."), (result.Ok, result.Message));
    }

    private ActionGroup Group => _test.Runtime.Editor.Catalog.Groups.Single(group => group.Name == "Controles do OBS");

    private IReadOnlyList<ActionOffer> Offers() => Group.Offers;

    private ActionOffer Describe(string button) => _test.Runtime.Editor.Catalog.Describe(
        _test.Runtime.Config.Current.Pages.SelectMany(page => page.Buttons).Single(candidate => candidate.Id == button).Action)!;

    /// <summary>Marca no OBS a opção que separa o som de uma fonte, e espera a lista oferecê-la.</summary>
    private async Task<ActionOffer> SeparateAsync(string input, string option)
    {
        await _obs.ChangeSettingAsync(input, option, true);
        await UntilAsync(() => Offers().Any(offer => offer.Label == $"Silenciar {input}"));
        return Offers().Single(offer => offer.Label == $"Silenciar {input}");
    }

    private ButtonState StateOf(string button) => _test.Runtime.Live.Buttons[button];

    private string Create(string offer, string name = "", string icon = "star")
    {
        var result = _test.Runtime.Editor.Apply(new CreateButton("main", name, icon, "#e5383b", offer));
        Assert.True(result.Ok, result.Message);
        return result.Id!;
    }

    private Task<ActionResult> PressAsync(string button, bool isConfirmed = false) => _test.Runtime.Actions.PressAsync(
        button, new Press(new PairedDevice("id", "Celular", "", default, default), isConfirmed), CancellationToken.None);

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
