using MeuDeck.Core.Config;
using MeuDeck.Core.Copies;
using MeuDeck.Core.Editing;
using MeuDeck.Core.Images;
using Microsoft.Extensions.Logging.Abstractions;

namespace MeuDeck.Tests;

/// <summary>O tema que a pessoa monta: cor, formato das teclas e uma foto.</summary>
public sealed class CustomThemeTests : IAsyncDisposable
{
    private readonly TestRuntime _test = new();

    private DeckConfig Current => _test.Runtime.Config.Current;

    private string PhotoFile => Path.Combine(_test.Folder, "theme-photo");

    public ValueTask DisposeAsync() => _test.DisposeAsync();

    [Fact]
    public async Task Tema_montado_continua_guardado_enquanto_outro_e_usado()
    {
        Done(new SetCustomTheme("#0B3A41", "round"));
        Assert.Equal(("custom", new CustomTheme("#0b3a41", "round")), (Current.Theme, Current.CustomTheme));
        Done(new SetTheme("white"));
        Assert.Equal(("white", new CustomTheme("#0b3a41", "round")), (Current.Theme, Current.CustomTheme));

        await using var again = new TestRuntime(_test.Folder);
        Assert.Equal(Current.CustomTheme, again.Runtime.Config.Current.CustomTheme);
    }

    [Theory]
    [InlineData("vermelho", "round", null, "cor ou o formato")]
    [InlineData("url(//x)", "round", null, "cor ou o formato")]
    [InlineData("#0b3a41", "estrela", null, "cor ou o formato")]
    [InlineData("#0b3a41", "round", "0123456789abcdef", "foto não chegou")]
    [InlineData("#0b3a41", "round", "../security.json", "foto não chegou")]
    public void O_que_nao_faz_sentido_e_recusado(string color, string shape, string? photo, string reason)
    {
        var before = Current;
        var result = _test.Runtime.Editor.Apply(new SetCustomTheme(color, shape, photo));
        Assert.False(result.Ok);
        Assert.Contains(reason, result.Message);
        Assert.Same(before, Current);
    }

    /// <summary>Recebida sem um pedido em seguida, ela não deixa nada no disco.</summary>
    [Fact]
    public async Task Foto_so_e_gravada_quando_o_tema_a_usa_e_continua_ao_reabrir()
    {
        var id = Receive(1);
        Assert.False(File.Exists(PhotoFile));
        Done(new SetCustomTheme("#102030", "square", id));
        Assert.Equal(Photo(1), File.ReadAllBytes(PhotoFile));
        Done(new SetCustomTheme("#102030", "round", id)); // mudar o formato não pede a foto de novo

        await using var again = new TestRuntime(_test.Folder);
        Assert.Equal(id, again.Runtime.Config.Current.CustomTheme!.Photo);
        Assert.Equal(Photo(1), again.Runtime.Photo.Find(id)!.Content);
        Assert.True(again.Runtime.Editor.Apply(new SetCustomTheme("#102030", "rounded", id)).Ok);
    }

    [Fact]
    public void Foto_nova_toma_o_lugar_da_antiga_e_sem_foto_nao_sobra_arquivo()
    {
        var first = Receive(1);
        Done(new SetCustomTheme("#102030", "square", first));
        var second = Receive(2);
        Done(new SetCustomTheme("#102030", "square", second));
        Assert.Equal(Photo(2), File.ReadAllBytes(PhotoFile));
        Assert.Null(_test.Runtime.Photo.Find(first));

        Done(new SetTheme("black")); // outro tema em uso: a foto espera
        Assert.True(File.Exists(PhotoFile));
        Done(new SetCustomTheme("#102030", "square"));
        Assert.False(File.Exists(PhotoFile));
    }

    /// <summary>A tela de montar o tema oferece isso logo depois de trocar a foto por uma cor.</summary>
    [Fact]
    public async Task Da_para_voltar_a_foto_ate_fechar_o_programa()
    {
        var id = Receive(1);
        Done(new SetCustomTheme("#102030", "square", id));
        Done(new SetCustomTheme("#ffffff", "square"));
        Done(new SetCustomTheme("#ffffff", "round"));
        Done(new SetCustomTheme("#102030", "round", id));
        Assert.Equal(Photo(1), File.ReadAllBytes(PhotoFile));

        Done(new SetCustomTheme("#ffffff", "round"));
        await using var again = new TestRuntime(_test.Folder);
        Assert.False(again.Runtime.Editor.Apply(new SetCustomTheme("#102030", "round", id)).Ok);
    }

    [Fact]
    public async Task Sem_o_arquivo_da_foto_ainda_da_para_mudar_o_resto()
    {
        var id = Receive(1);
        Done(new SetCustomTheme("#102030", "square", id));
        File.Delete(PhotoFile);

        await using var again = new TestRuntime(_test.Folder);
        Assert.Null(again.Runtime.Photo.Find(id));
        Assert.True(again.Runtime.Editor.Apply(new SetCustomTheme("#102030", "round", id)).Ok);
        // Escolhida de novo, a mesma foto volta para o disco.
        Assert.Equal(id, again.Runtime.Photo.Receive(Photo(1))!.Id);
        Assert.True(again.Runtime.Editor.Apply(new SetCustomTheme("#102030", "round", id)).Ok);
        Assert.Equal(Photo(1), File.ReadAllBytes(PhotoFile));
    }

    [Fact]
    public async Task Copia_leva_a_foto_para_outro_pc()
    {
        var id = Receive(1);
        Done(new SetCustomTheme("#102030", "round", id));
        var file = Path.Combine(_test.Folder, "meu painel.meudeck");
        _test.Runtime.Copies.TakeCopy().Write(file);

        await using var other = new TestRuntime();
        other.Runtime.Restore(PanelCopy.Read(file));
        Assert.Equal(new CustomTheme("#102030", "round", id), other.Runtime.Config.Current.CustomTheme);
        Assert.Equal(Photo(1), other.Runtime.Photo.Find(id)!.Content);

        // Uma de antes do tema montado mantém o de agora, com a foto dele.
        other.Runtime.Restore(PanelCopy.Create(DateTimeOffset.Now, DeckConfig.CreateDefault(), []));
        Assert.Equal(id, other.Runtime.Config.Current.CustomTheme!.Photo);
        Assert.NotNull(other.Runtime.Photo.Find(id));
    }

    /// <summary>A foto de agora também fica na cópia feita antes de restaurar, para dar para voltar atrás.</summary>
    [Fact]
    public void Restaurar_um_tema_so_com_cor_tira_a_foto_mas_ela_fica_na_copia_de_antes()
    {
        var plain = DeckConfig.CreateDefault() with { Theme = "custom", CustomTheme = new CustomTheme("#ffffff", "round") };
        var id = Receive(1);
        Done(new SetCustomTheme("#102030", "square", id));
        _test.Runtime.Restore(PanelCopy.Create(DateTimeOffset.Now, plain, []));
        Assert.Equal(plain.CustomTheme, Current.CustomTheme);
        Assert.False(File.Exists(PhotoFile));

        _test.Runtime.Restore(_test.Runtime.Copies.ReadKept()[0].Copy);
        Assert.Equal(new CustomTheme("#102030", "square", id), Current.CustomTheme);
        Assert.Equal(Photo(1), File.ReadAllBytes(PhotoFile));
    }

    /// <summary>Um arquivo mexido por fora não pode deixar o tema à espera de uma foto que não existe.</summary>
    [Fact]
    public void Copia_com_foto_estragada_vale_so_com_a_cor()
    {
        var panel = DeckConfig.CreateDefault() with { Theme = "custom", CustomTheme = new CustomTheme("#102030", "round", "0123456789abcdef") };
        foreach (var photo in new[] { "não é uma foto"u8.ToArray(), [.. Photo(1), .. new byte[ThemePhoto.MaxBytes]] })
        {
            _test.Runtime.Restore(PanelCopy.Create(DateTimeOffset.Now, panel, [], photo));
            Assert.Equal(new CustomTheme("#102030", "round"), Current.CustomTheme);
            Assert.False(File.Exists(PhotoFile));
        }
    }

    /// <summary>Ao ligar o PC, antivírus e indexadores leem tudo de uma vez.</summary>
    [Fact]
    public void Arquivo_em_uso_ao_abrir_e_lido_depois()
    {
        File.WriteAllBytes(PhotoFile, Photo(1));
        var photo = new ThemePhoto(_test.Folder, NullLogger<ThemePhoto>.Instance);
        var id = PanelImage.TryCreate(Photo(1))!.Id;
        using (File.Open(PhotoFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Null(photo.Find(id));
        Assert.Equal(Photo(1), photo.Find(id)!.Content);
    }

    [Fact]
    public void Disco_que_nao_aceita_a_foto_deixa_o_tema_como_estava()
    {
        var before = Current;
        Directory.CreateDirectory(PhotoFile); // uma pasta no lugar do arquivo: a gravação falha
        var result = _test.Runtime.Editor.Apply(new SetCustomTheme("#102030", "round", Receive(1)));
        Assert.False(result.Ok);
        Assert.Contains("não conseguiu guardar", result.Message);
        Assert.Same(before, Current);
    }

    private static byte[] Photo(byte variation) => [0xFF, 0xD8, 0xFF, variation];

    private string Receive(byte variation) => _test.Runtime.Photo.Receive(Photo(variation))!.Id;

    private void Done(DeckEdit edit)
    {
        var result = _test.Runtime.Editor.Apply(edit);
        Assert.Null(result.Message);
        Assert.True(result.Ok);
    }
}
