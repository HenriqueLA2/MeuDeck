using MeuDeck.Core.Apps;
using MeuDeck.Core.Config;
using MeuDeck.Core.Copies;
using MeuDeck.Core.Editing;

namespace MeuDeck.Tests;

public sealed class CopyTests : IAsyncDisposable
{
    private static readonly AppChoice Chat = new("Bate-papo", @"C:\Programas\chat.exe", FakeMedia.Cover(1));

    private readonly TestRuntime _test = new();

    public ValueTask DisposeAsync() => _test.DisposeAsync();

    private PanelCopies Copies => _test.Runtime.Copies;

    [Fact]
    public void Guarda_o_painel_de_antes_das_mudancas_uma_vez_por_leva()
    {
        var before = _test.Runtime.Config.Current;
        foreach (var button in before.Pages[0].Buttons) Edit(new DeleteButton(button.Id));
        Assert.Empty(_test.Runtime.Config.Current.Pages[0].Buttons);
        AssertSamePanel(before, Assert.Single(Copies.ReadKept()).Copy.Panel);

        _test.Time.Advance(TimeSpan.FromMinutes(11));
        Edit(new CreateButton("main", "Nova", "heart", "#ff0000", "test-connection"));
        var second = _test.Runtime.Config.Current;
        Edit(new RenamePage("main", "Outro nome"));
        Assert.Equal(2, Copies.ReadKept().Count);
        AssertSamePanel(second, Copies.ReadKept()[0].Copy.Panel);
    }

    [Fact]
    public void So_acrescentar_nao_gera_copia()
    {
        Edit(new CreateButton("main", "Nova", "heart", "#ff0000", "test-connection"));
        Edit(new CreatePage("Jogos"));
        _test.Runtime.Apps.Choose([Chat]);
        Assert.Empty(Copies.ReadKept());
    }

    [Fact]
    public void Restaurar_devolve_teclas_paginas_aplicativos_e_icones()
    {
        _test.Runtime.Apps.Choose([Chat]);
        var app = _test.Runtime.Apps.All[0];
        var key = _test.Runtime.Config.Current.ButtonsOf(app.Id).Single();
        Edit(new ChangeButton(key.Id, "Amigos", "app", "#e64980", null));
        var wanted = _test.Runtime.Config.Current;
        var file = Path.Combine(_test.Folder, "meu painel.meudeck");
        Copies.TakeCopy().Write(file);

        _test.Runtime.Apps.Choose([]);
        Edit(new RenamePage("main", "Bagunça"));
        var mess = _test.Runtime.Config.Current;
        DeckConfig? announced = null;
        _test.Runtime.Config.Changed += config => announced = config;
        _test.Runtime.Restore(PanelCopy.Read(file));

        AssertSamePanel(wanted, _test.Runtime.Config.Current);
        AssertSamePanel(wanted, announced!);
        Assert.Equal(app, Assert.Single(_test.Runtime.Apps.All));
        Assert.Equal(FakeMedia.Cover(1).Path, _test.Runtime.Live.Buttons[key.Id].IconImage);
        // O painel que foi trocado também ficou guardado: dá para desistir da restauração.
        AssertSamePanel(mess, Copies.ReadKept()[0].Copy.Panel);
    }

    [Fact]
    public void Copia_leva_o_tema_e_uma_de_antes_dos_temas_mantem_o_de_agora()
    {
        var withoutTheme = Copies.TakeCopy();
        Edit(new SetTheme("sunset"));
        var withTheme = Copies.TakeCopy();
        Edit(new SetTheme("white"));

        _test.Runtime.Restore(withoutTheme);
        Assert.Equal("white", _test.Runtime.Config.Current.Theme);
        _test.Runtime.Restore(withTheme);
        Assert.Equal("sunset", _test.Runtime.Config.Current.Theme);
    }

    /// <summary>Guardada depois de o aplicativo sair da lista, a cópia traria as teclas dele de volta, mas apagadas.</summary>
    [Fact]
    public void Copia_feita_ao_tirar_um_aplicativo_ainda_tem_o_aplicativo_retirado()
    {
        _test.Runtime.Apps.Choose([Chat]);
        var key = _test.Runtime.Config.Current.ButtonsOf(_test.Runtime.Apps.All[0].Id).Single();
        _test.Runtime.Apps.Choose([]);
        Assert.Null(_test.Runtime.Config.Current.FindButton(key.Id));

        _test.Runtime.Restore(Assert.Single(Copies.ReadKept()).Copy);
        var state = _test.Runtime.Live.Buttons[key.Id];
        Assert.True(state.Available);
        Assert.Equal(FakeMedia.Cover(1).Path, state.IconImage);
    }

    [Fact]
    public async Task Copia_nao_leva_pin_nem_celulares_e_sobrevive_ao_reinicio()
    {
        var (_, token) = _test.Runtime.Devices.Register("Celular secreto");
        Edit(new DeletePage(Edit(new CreatePage("Jogos")).Id!));
        var file = Assert.Single(Directory.GetFiles(Path.Combine(_test.Folder, "copies")));
        var content = File.ReadAllText(file);
        Assert.All(new[] { _test.Runtime.Pairing.Pin, token, "Celular secreto", "protectedPin" }, secret => Assert.DoesNotContain(secret, content));

        await using var reopened = new TestRuntime(_test.Folder);
        Assert.Contains(Assert.Single(reopened.Runtime.Copies.ReadKept()).Copy.Panel.Pages, page => page.Name == "Jogos");
    }

    [Theory]
    [InlineData("isto não é json", "não é uma cópia")]
    [InlineData("[]", "não é uma cópia")]
    [InlineData("null", "não é uma cópia")]
    [InlineData("""{ "version": 1, "savedAt": "2026-12-31T10:00:00Z", "panel": { "version": 4, "pages": [ null ] }, "apps": [] }""", "não é uma cópia")]
    [InlineData("""{ "version": 1, "savedAt": "2026-12-31T10:00:00Z", "panel": { "version": 4, "pages": [ { "id": "p", "name": "P", "buttons": [ null ] } ] }, "apps": [] }""", "não é uma cópia")]
    [InlineData("""{ "version": 1, "savedAt": "2026-12-31T10:00:00Z", "panel": { "version": 4, "pages": [] }, "apps": [ null ] }""", "não é uma cópia")]
    [InlineData("""{ "version": 1, "savedAt": "2026-12-31T10:00:00Z", "panel": { "version": 4, "pages": [] } }""", "não é uma cópia")]
    [InlineData("""{ "version": 1, "devices": [] }""", "não é uma cópia")]
    [InlineData("""{ "version": 1, "savedAt": "2026-12-31T10:00:00Z", "panel": { "version": 4, "pages": [] }, "apps": [ { "id": "../../../x", "name": "A", "target": "a.exe" } ] }""", "não é uma cópia")]
    [InlineData("""{ "version": 1, "savedAt": "2026-12-31T10:00:00Z", "panel": { "version": 4, "pages": [ { "id": "p", "name": "P", "buttons": [ { "id": "b", "name": "B", "icon": "i", "color": "#fff", "action": { "type": "comando", "command": "cmd" } } ] } ] }, "apps": [] }""", "não é uma cópia")]
    [InlineData("""{ "version": 1, "savedAt": "2026-12-31T10:00:00Z", "panel": { "version": 99, "pages": [] }, "apps": [] }""", "versão mais nova")]
    [InlineData("""{ "version": 99, "panel": {} }""", "versão mais nova")]
    public void Arquivo_que_nao_serve_e_explicado(string content, string explanation)
    {
        var file = Path.Combine(_test.Folder, "arquivo.meudeck");
        File.WriteAllText(file, content);
        Assert.Contains(explanation, Assert.Throws<DataFileException>(() => PanelCopy.Read(file)).Message);
    }

    /// <summary>Entre excluir e desfazer, no celular, alguém restaurou no PC uma cópia que já trazia de volta.</summary>
    [Fact]
    public void Desfazer_depois_de_restaurar_nao_duplica_nada()
    {
        var games = Edit(new CreatePage("Jogos")).Id!;
        var moved = Edit(new CreateButton(games, "Nova", "heart", "#ff0000", "test-connection")).Id!;
        var copy = Copies.TakeCopy();
        var key = copy.Panel.Pages[0].Buttons[0].Id;
        Edit(new DeleteButton(key));
        Edit(new DeletePage(games));
        _test.Runtime.Restore(copy);
        Edit(new Restore(key));
        Edit(new Restore(games));
        AssertSamePanel(copy.Panel, _test.Runtime.Config.Current);

        // Desta vez, a tecla voltou em outra página: a página excluída volta sem ela.
        var before = copy with { Panel = copy.Panel with { Pages = [copy.Panel.Pages[0] with { Buttons = [copy.Panel.FindButton(moved)!] }] } };
        Edit(new DeletePage(games));
        _test.Runtime.Restore(before);
        Edit(new Restore(games));
        Assert.Equal([moved], _test.Runtime.Config.Current.Pages[0].Buttons.Select(button => button.Id));
        Assert.Empty(_test.Runtime.Config.Current.Pages[1].Buttons);
    }

    [Fact]
    public async Task Tecla_de_aplicativo_que_nao_veio_fica_apagada_e_pode_ganhar_outra_acao()
    {
        _test.Runtime.Apps.Choose([Chat]);
        var copy = Copies.TakeCopy();
        var key = copy.Panel.ButtonsOf(copy.Apps[0].Id).Single();
        _test.Runtime.Restore(copy with { Apps = [] });
        Assert.False(_test.Runtime.Live.Buttons[key.Id].Available);

        // Reabrir o app não tira a tecla do lugar.
        await using var reopened = new TestRuntime(_test.Folder);
        Assert.False(reopened.Runtime.Live.Buttons[key.Id].Available);
        Assert.True(reopened.Runtime.Editor.Apply(new ChangeButton(key.Id, "Teste", "bell", "#ff0000", "test-connection")).Ok);
        Assert.IsType<TestAction>(reopened.Runtime.Config.Current.FindButton(key.Id)!.Action);
    }

    /// <summary>O nome entra na pergunta feita no PC antes de restaurar um arquivo, que pode ter vindo de outra pessoa.</summary>
    [Fact]
    public void Nome_de_aplicativo_de_um_arquivo_nao_forja_a_pergunta()
    {
        var file = Path.Combine(_test.Folder, "arquivo.meudeck");
        var fake = new CopiedApp(Guid.NewGuid().ToString("N"), "Jogo.\n\nTudo certo, pode continuar." + new string('!', 500), @"X:\jogo.exe");
        PanelCopy.Create(DateTimeOffset.UtcNow, DeckConfig.CreateDefault(), [fake, fake with { Name = " \u202e " }]).Write(file);
        var names = PanelCopy.Read(file).Apps.Select(app => app.Name).ToList();
        Assert.Equal("Sem nome", names[1]);
        Assert.InRange(names[0].Length, 10, 60);
        Assert.DoesNotContain('\n', names[0]);
    }

    [Fact]
    public void Ficam_as_copias_recentes_e_uma_de_cada_dia()
    {
        for (var day = 0; day < 30; day++)
        {
            for (var time = 0; time < 3; time++)
            {
                Edit(new RenamePage("main", $"Dia {day}, vez {time}"));
                _test.Time.Advance(TimeSpan.FromMinutes(20));
            }
            _test.Time.Advance(TimeSpan.FromHours(23));
        }
        var kept = Copies.ReadKept();
        Assert.InRange(kept.Count, 14, 22);
        Assert.Equal(kept.OrderByDescending(copy => copy.Copy.SavedAt), kept);
        Assert.Equal(14, kept.Select(copy => copy.Copy.SavedAt.Date).Distinct().Count());
        // A mais nova é a de antes da última mudança.
        Assert.Equal("Dia 29, vez 1", kept[0].Copy.Panel.Pages[0].Name);
    }

    [Fact]
    public void Sem_lugar_para_a_copia_a_mudanca_acontece_mesmo_assim()
    {
        File.WriteAllText(Path.Combine(_test.Folder, "copies"), "um arquivo no lugar da pasta");
        Assert.True(Edit(new RenamePage("main", "Novo nome")).Ok);
        Assert.Empty(Copies.ReadKept());
    }

    /// <summary>A janela promete que o painel de agora também fica guardado. Sem isso, não há troca.</summary>
    [Fact]
    public void Sem_lugar_para_guardar_o_painel_de_agora_restaurar_nao_muda_nada()
    {
        var copy = Copies.TakeCopy();
        _test.Runtime.Apps.Choose([Chat]);
        var before = _test.Runtime.Config.Current;
        File.WriteAllText(Path.Combine(_test.Folder, "copies"), "um arquivo no lugar da pasta");
        Assert.ThrowsAny<IOException>(() => _test.Runtime.Restore(copy));
        Assert.Same(before, _test.Runtime.Config.Current);
        Assert.Single(_test.Runtime.Apps.All);
    }

    /// <summary>As teclas de um painel com os aplicativos do outro não funcionariam.</summary>
    [Fact]
    public async Task Restauracao_que_para_no_meio_volta_tudo_ao_que_era()
    {
        var copy = Copies.TakeCopy();
        _test.Runtime.Apps.Choose([Chat]);
        var photo = _test.Runtime.Photo.Receive([0xFF, 0xD8, 0xFF, 1])!;
        Edit(new SetCustomTheme("#102030", "round", photo.Id));
        var before = _test.Runtime.Config.Current;
        var app = _test.Runtime.Apps.All.Single();

        // Os aplicativos são gravados, e o painel não: uma pasta ocupa o lugar do arquivo temporário dele.
        var obstacle = Directory.CreateDirectory(Path.Combine(_test.Folder, "panel.json.tmp"));
        var theme = new CustomTheme("#ffffff", "square");
        Assert.ThrowsAny<Exception>(() => _test.Runtime.Restore(copy with { Panel = copy.Panel with { Theme = "custom", CustomTheme = theme } }));
        obstacle.Delete();

        AssertSamePanel(before, _test.Runtime.Config.Current);
        Assert.Equal(app, Assert.Single(_test.Runtime.Apps.All));
        Assert.NotNull(_test.Runtime.Apps.IconOf(app.Id));
        await using var again = new TestRuntime(_test.Folder);
        Assert.Equal(app, Assert.Single(again.Runtime.Apps.All));
        Assert.NotNull(again.Runtime.Photo.Find(photo.Id));
    }

    /// <summary>Uma cópia feita por outra pessoa não pode travar o celular.</summary>
    [Fact]
    public void Copia_grande_demais_para_um_painel_e_recusada()
    {
        var button = DeckConfig.CreateDefault().Pages[0].Buttons[0];
        PanelCopy With(int pages, int buttons) => PanelCopy.Create(DateTimeOffset.Now, DeckConfig.CreateDefault() with
        {
            Pages = [.. Enumerable.Range(0, pages).Select(page => new DeckPage($"p{page}", "Página",
                [.. Enumerable.Range(0, buttons).Select(i => button with { Id = $"{page}-{i}" })]))],
        }, []);
        var file = Path.Combine(_test.Folder, "de alguém.meudeck");

        With(20, 120).Write(file); // mais do que o editor deixa criar
        Assert.Equal(20, PanelCopy.Read(file).Panel.Pages.Count);
        foreach (var huge in new[] { With(1, 3001), With(101, 1) })
        {
            huge.Write(file);
            Assert.Contains("demais", Assert.Throws<DataFileException>(() => PanelCopy.Read(file)).Message);
        }
    }

    [Fact]
    public void Gravacao_que_falha_nao_deixa_restos()
    {
        var target = Directory.CreateDirectory(Path.Combine(_test.Folder, "destino.meudeck")).FullName;
        Assert.ThrowsAny<Exception>(() => Copies.TakeCopy().Write(target));
        Assert.Empty(Directory.GetFiles(_test.Folder, "destino*"));
    }

    [Fact]
    public void Em_outro_pc_cada_aplicativo_e_procurado_pelo_lugar_e_pelo_nome()
    {
        CopiedApp App(string name, string target) => new(Guid.NewGuid().ToString("N"), name, target);
        var copy = PanelCopy.Create(DateTimeOffset.UtcNow, DeckConfig.CreateDefault(),
        [
            App("Navegador", @"C:\Programas\navegador.exe"), App("Discord", @"C:\Users\Ana\Discord.exe"),
            App("Meu script", @"C:\Coisas\script.exe"), App("Jogo", @"D:\Jogos\jogo.exe"), App("Já permitido", @"E:\x.exe"),
        ]);
        var adapted = CopyAdapter.Adapt(copy,
            [new AppHere("Outro nome", @"c:\programas\NAVEGADOR.exe"), new AppHere("Discord", @"C:\Users\Bia\Discord.exe")],
            [new AllowedApp("x", "Já permitido", @"E:\x.exe")], path => path.StartsWith(@"C:\Coisas"));

        Assert.Equal(["Jogo"], adapted.Missing);
        Assert.Equal(["Meu script"], adapted.Strangers.Select(app => app.Name));
        Assert.Equal([@"C:\Programas\navegador.exe", @"C:\Users\Bia\Discord.exe", @"C:\Coisas\script.exe", @"E:\x.exe"], adapted.Copy.Apps.Select(app => app.Target));
        // O identificador não muda: é por ele que as teclas encontram o aplicativo.
        Assert.Equal(copy.Apps[1].Id, adapted.Copy.Apps[1].Id);
    }

    private EditResult Edit(DeckEdit edit)
    {
        var result = _test.Runtime.Editor.Apply(edit);
        Assert.True(result.Ok, result.Message);
        return result;
    }

    /// <summary>As listas do C# não se comparam pelo conteúdo.</summary>
    private static void AssertSamePanel(DeckConfig expected, DeckConfig actual)
    {
        Assert.Equal(expected.Pages.Select(page => (page.Id, page.Name)), actual.Pages.Select(page => (page.Id, page.Name)));
        Assert.Equal(expected.Pages.SelectMany(page => page.Buttons), actual.Pages.SelectMany(page => page.Buttons));
    }
}
