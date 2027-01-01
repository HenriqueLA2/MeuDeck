using MeuDeck.Core.Actions;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Config;
using MeuDeck.Core.Editing;

namespace MeuDeck.Tests;

public sealed class EditingTests : IAsyncDisposable
{
    private const string Red = "#e5383b";
    private const string Next = "spotify-next";
    private const string Previous = "spotify-previous";
    private const string Play = "spotify-play-pause";
    private const string Test = "test-connection";

    private readonly TestRuntime _test = new();

    public ValueTask DisposeAsync() => _test.DisposeAsync();

    // ---------- tema ----------

    [Fact]
    public async Task Tema_escolhido_continua_ao_reabrir_e_nao_mexe_nas_teclas()
    {
        Assert.Null(Current.Theme);
        var pages = Current.Pages;
        foreach (var theme in new[] { "white", "sunset", "bonfire", "blocks", "future", "black" })
        {
            Done(new SetTheme(theme));
            Assert.Equal(theme, Current.Theme);
        }
        Assert.Same(pages, Current.Pages);

        Done(new SetTheme("bonfire"));
        await using var again = new TestRuntime(_test.Folder);
        Assert.Equal("bonfire", again.Runtime.Config.Current.Theme);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Branco")]
    [InlineData("../white")]
    public void Tema_que_o_pc_nao_conhece_e_recusado(string theme) => Refused(new SetTheme(theme), "não conhece esse tema");

    /// <summary>Experimentar os temas não perde nada, e as cópias são poucas: não podem ser gastas com isso.</summary>
    [Fact]
    public void Trocar_de_tema_nao_gera_copia_de_seguranca()
    {
        Done(new SetTheme("white"));
        Done(new SetTheme("blocks"));
        Assert.Empty(_test.Runtime.Copies.ReadKept());
    }

    // ---------- criar e mudar teclas ----------

    [Fact]
    public async Task Tecla_criada_entra_no_fim_da_pagina_e_continua_la_ao_reabrir()
    {
        var id = Done(new CreateButton("main", "  Pular  ", "music", "#E5383B", Next));
        Assert.Equal(id, Page().Buttons[^1].Id);

        await using var again = new TestRuntime(_test.Folder);
        Assert.Equal(
            new DeckButton(id!, "Pular", "music", Red, new MediaAction(MediaCommand.Next)),
            again.Runtime.Config.Current.FindButton(id!));
    }

    [Fact]
    public void Mudar_a_aparencia_mantem_a_acao()
    {
        Done(new ChangeButton(Next, "Pular", "star", Red));
        Assert.Equal(new DeckButton(Next, "Pular", "star", Red, new MediaAction(MediaCommand.Next)), Find(Next));
    }

    [Fact]
    public void Trocar_a_acao_mantem_o_lugar_e_a_aparencia()
    {
        _test.Runtime.Apps.Choose([new AppChoice("Navegador", "navegador.exe", null)]);
        Done(new ChangeButton(Next, "Internet", "globe", Red, $"app:{_test.Runtime.Apps.All[0].Id}"));
        Assert.Equal(new AppAction(_test.Runtime.Apps.All[0].Id), Find(Next).Action);
        Assert.Equal(Next, Page().Buttons[2].Id);
    }

    [Fact]
    public void Nome_em_branco_vira_o_da_acao() =>
        Assert.Equal("Próxima", Find(Done(new CreateButton("main", " \t ", "next", Red, Next))!).Name);

    [Theory]
    [InlineData("linha 1\r\n2024 INFO falso", "linha 12024 INFO falso")]
    [InlineData("\u0000\u001b[31mvermelho", "[31mvermelho")]
    public void Nome_fica_em_uma_linha_e_sem_caracteres_invisiveis(string name, string expected)
    {
        Done(new ChangeButton(Next, name, "next", Red));
        Assert.Equal(expected, Find(Next).Name);
    }

    [Fact]
    public void Nome_comprido_e_cortado_sem_partir_um_emoji()
    {
        Done(new ChangeButton(Next, new string('a', 59) + "🎮🎮", "next", Red));
        Assert.Equal(new string('a', 59), Find(Next).Name);
    }

    [Theory]
    [InlineData("next", "red")]
    [InlineData("next", "#fff")]
    [InlineData("next", "#12345g")]
    [InlineData("next", "url(https://site-malicioso.example)")]
    [InlineData("", Red)]
    [InlineData("<svg onload=alert(1)>", Red)]
    [InlineData("../segredo", Red)]
    public void Icone_ou_cor_invalidos_sao_recusados(string icon, string color)
    {
        Refused(new ChangeButton(Next, "Pular", icon, color), "não é válido");
        Refused(new CreateButton("main", "Pular", icon, color, Next), "não é válido");
    }

    // ---------- só ações oferecidas pelo PC ----------

    [Theory]
    [InlineData("calc.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("app:calc.exe")]
    [InlineData("app:")]
    [InlineData("scene:Jogo")]
    [InlineData("")]
    [InlineData("{\"type\":\"app\",\"app\":\"x\"}")]
    public void Acao_que_o_pc_nao_ofereceu_nao_entra_em_tecla_nenhuma(string action)
    {
        Refused(new CreateButton("main", "Intruso", "app", Red, action), "não está mais disponível");
        Refused(new ChangeButton(Next, "Intruso", "app", Red, action), "não está mais disponível");
    }

    [Fact]
    public void Aplicativo_retirado_da_lista_no_pc_deixa_de_ser_oferecido()
    {
        _test.Runtime.Apps.Choose([new AppChoice("Navegador", "navegador.exe", null)]);
        var key = $"app:{_test.Runtime.Apps.All[0].Id}";
        Done(new CreateButton("main", "Navegador", "app", Red, key));
        _test.Runtime.Apps.Choose([]);
        Assert.DoesNotContain(Page().Buttons, button => button.Name == "Navegador");
        Refused(new CreateButton("main", "Navegador", "app", Red, key), "não está mais disponível");
    }

    [Fact]
    public void Lista_de_acoes_explica_o_que_falta_e_nao_revela_onde_os_programas_estao()
    {
        _test.Runtime.Apps.Choose([new AppChoice("Navegador", @"C:\Programas\navegador.exe", FakeMedia.Cover(1))]);
        var groups = _test.Runtime.Editor.Catalog.Groups.ToDictionary(group => group.Name);
        Assert.Equal(["Música e vídeo", "Cenas do OBS", "Controles do OBS", "Aplicativos", "Outras"], groups.Keys);
        Assert.Equal("O OBS não foi encontrado no PC.", groups["Cenas do OBS"].Note);

        var app = Assert.Single(groups["Aplicativos"].Offers);
        Assert.Equal(("Navegador", FakeMedia.Cover(1).Path), (app.Label, app.IconImage));
        Assert.DoesNotContain("navegador.exe", app.ToString());
        var keys = groups.Values.SelectMany(group => group.Offers).Select(offer => offer.Key).ToList();
        Assert.Equal(keys.Distinct(), keys);
    }

    // ---------- mover ----------

    [Theory]
    [InlineData(Test, Previous, new[] { Test, Previous, Play, Next })]
    [InlineData(Previous, Test, new[] { Play, Next, Previous, Test })]
    [InlineData(Previous, null, new[] { Play, Next, Test, Previous })]
    [InlineData(Previous, "tecla-que-sumiu", new[] { Play, Next, Test, Previous })]
    public void Mover_na_mesma_pagina(string moved, string? before, string[] expected)
    {
        Done(new MoveButtons([moved], "main", before));
        Assert.Equal(expected, Page().Buttons.Select(button => button.Id));
    }

    [Fact]
    public void Mover_varias_para_outra_pagina_mantem_a_ordem_pedida()
    {
        var page = Done(new CreatePage("Música"))!;
        Done(new MoveButtons([Next], page));
        Done(new MoveButtons([Play, Previous, Play], page, Next));
        Assert.Equal([Play, Previous, Next], Page(page).Buttons.Select(button => button.Id));
        Assert.Equal([Test], Page().Buttons.Select(button => button.Id));
    }

    [Fact]
    public void Mover_o_que_nao_existe_e_recusado()
    {
        Refused(new MoveButtons([Next, "outra"], "main"), "Essa tecla não existe mais.");
        Refused(new MoveButtons([Next], "outra"), "Essa página não existe mais.");
    }

    // ---------- excluir e desfazer ----------

    [Fact]
    public void Excluir_e_desfazer_devolve_a_tecla_ao_mesmo_lugar()
    {
        var before = Current;
        Done(new DeleteButton(Play));
        Assert.Null(Current.FindButton(Play));
        Assert.Equal(Play, Done(new Restore(Play)));
        Assert.Equal(before.Pages[0].Buttons, Page().Buttons);
        Refused(new Restore(Play), "Não dá mais para desfazer.");
    }

    [Fact]
    public void Tecla_volta_para_o_comeco_do_painel_se_a_pagina_dela_sumiu()
    {
        var page = Done(new CreatePage("Música"))!;
        Done(new MoveButtons([Next], page));
        Done(new DeleteButton(Next));
        Done(new DeletePage(page));
        Done(new Restore(Next));
        Assert.Contains(Page().Buttons, button => button.Id == Next);
    }

    // ---------- páginas ----------

    [Fact]
    public void Pagina_e_criada_renomeada_movida_e_excluida_com_as_teclas()
    {
        var music = Done(new CreatePage("Música"))!;
        var third = Done(new CreatePage(" "))!;
        Assert.Equal(["Principal", "Música", "Página 3"], PageNames());

        Done(new RenamePage(third, "Jogos"));
        Done(new RenamePage(music, "\n"));
        Done(new MovePage(third, "main"));
        Assert.Equal(["Jogos", "Principal", "Música"], PageNames());
        Done(new MovePage(third));
        Assert.Equal(["Principal", "Música", "Jogos"], PageNames());

        Done(new MoveButtons([Next], music));
        Done(new DeletePage(music));
        Assert.Null(Current.FindButton(Next));
        Done(new Restore(music));
        Assert.Equal(["Principal", "Música", "Jogos"], PageNames());
        Assert.Equal([Next], Page(music).Buttons.Select(button => button.Id));
    }

    [Fact]
    public void A_ultima_pagina_nao_pode_ser_excluida() => Refused(new DeletePage("main"), "pelo menos uma página");

    [Fact]
    public void Ha_um_limite_de_paginas_e_de_teclas()
    {
        for (var i = 0; i < 19; i++) Done(new CreatePage(""));
        Refused(new CreatePage(""), "limite");
        for (var i = 0; i < 96; i++) Done(new CreateButton("main", "Outra", "next", Red, Next));
        Refused(new CreateButton("main", "Outra", "next", Red, Next), "até 100 teclas");
        Done(new MoveButtons([Next], "main")); // mudar a ordem de uma página cheia continua possível
    }

    [Fact]
    public void Aplicativo_novo_entra_na_pagina_em_que_os_outros_estao()
    {
        AppChoice browser = new("Navegador", "navegador.exe", null), chat = new("Bate-papo", "bate-papo.exe", null);
        _test.Runtime.Apps.Choose([browser]);
        var page = Done(new CreatePage("Aplicativos"))!;
        Done(new MoveButtons([Page().Buttons.Single(button => button.Name == "Navegador").Id], page));
        _test.Runtime.Apps.Choose([browser, chat]);
        Assert.Equal(["Navegador", "Bate-papo"], Page(page).Buttons.Select(button => button.Name));
    }

    // ---------- aparência escolhida x aparência ao vivo ----------

    [Fact]
    public void Tecla_da_musica_sem_a_capa_fica_com_o_nome_e_o_icone_escolhidos()
    {
        var plain = Done(new CreateButton("main", "Som", "music", Red, "spotify-play-pause-plain"))!;
        _test.Media.Play("Águas de março", cover: FakeMedia.Cover(1));

        Assert.Equal(new ButtonState(), StateOf(plain));
        Assert.Equal(("Águas de março", FakeMedia.Cover(1).Path, "pause"), (StateOf(Play).Name, StateOf(Play).Image, StateOf(Play).Icon));
        Done(new ChangeButton(Play, "Tocar", "headphones", Red));
        Assert.Null(StateOf(Play).Icon);
    }

    [Fact]
    public void Icone_escolhido_pela_pessoa_fica_no_lugar_do_icone_do_aplicativo()
    {
        _test.Runtime.Apps.Choose([new AppChoice("Navegador", "navegador.exe", FakeMedia.Cover(1))]);
        var button = Page().Buttons.Single(button => button.Name == "Navegador");
        Assert.NotNull(StateOf(button.Id).IconImage);
        Done(new ChangeButton(button.Id, "Navegador", "globe", Red));
        Assert.Null(StateOf(button.Id).IconImage);
    }

    // ---------- arquivo ----------

    [Fact]
    public void Sem_conseguir_gravar_nada_muda_e_o_celular_fica_sabendo()
    {
        var obstacle = Directory.CreateDirectory(Path.Combine(_test.Folder, "panel.json.tmp"));
        Refused(new DeleteButton(Next), "não conseguiu guardar");
        obstacle.Delete();
        Done(new DeleteButton(Next));
    }

    [Fact]
    public async Task Arquivo_editado_a_mao_com_identificadores_repetidos_e_arrumado()
    {
        const string button = """{ "id": "b", "name": "Botão", "icon": "star", "color": "#ff0000", "action": { "type": "test" } }""";
        File.WriteAllText(
            Path.Combine(_test.Folder, "panel.json"),
            $$"""{ "version": 4, "pages": [ { "id": "p", "name": "A", "buttons": [ {{button}}, {{button}} ] }, { "id": "p", "name": "B", "buttons": [ {{button}} ] } ] }""");
        await using var again = new TestRuntime(_test.Folder);
        var pages = again.Runtime.Config.Current.Pages;
        Assert.Equal(2, pages.Select(page => page.Id).Distinct().Count());
        Assert.Equal(3, pages.SelectMany(page => page.Buttons).Select(button => button.Id).Distinct().Count());
        Assert.Equal(("p", "b"), (pages[0].Id, pages[0].Buttons[0].Id));

        await using var third = new TestRuntime(_test.Folder);
        Assert.Equal(pages[1].Id, third.Runtime.Config.Current.Pages[1].Id); // o conserto foi gravado
    }

    [Fact]
    public async Task Arquivo_sem_paginas_ganha_uma_para_o_celular_poder_criar_teclas()
    {
        File.WriteAllText(Path.Combine(_test.Folder, "panel.json"), """{ "version": 4, "pages": [] }""");
        await using var again = new TestRuntime(_test.Folder);
        Assert.True(again.Runtime.Editor.Apply(new CreateButton("main", "", "next", Red, Next)).Ok);
    }

    private DeckConfig Current => _test.Runtime.Config.Current;

    private DeckPage Page(string id = "main") => Current.Pages.Single(page => page.Id == id);

    private DeckButton Find(string id) => Current.FindButton(id)!;

    private IEnumerable<string> PageNames() => Current.Pages.Select(page => page.Name);

    private ButtonState StateOf(string id) => _test.Runtime.Live.Buttons[id];

    /// <summary>Pede a mudança, que precisa dar certo, e devolve o identificador do que foi criado.</summary>
    private string? Done(DeckEdit edit)
    {
        var result = _test.Runtime.Editor.Apply(edit);
        Assert.Null(result.Message);
        Assert.True(result.Ok);
        return result.Id;
    }

    /// <summary>Pede a mudança, que precisa ser recusada sem mexer em nada.</summary>
    private void Refused(DeckEdit edit, string reason)
    {
        var before = Current;
        var result = _test.Runtime.Editor.Apply(edit);
        Assert.False(result.Ok);
        Assert.Contains(reason, result.Message);
        Assert.Same(before, Current);
    }
}
