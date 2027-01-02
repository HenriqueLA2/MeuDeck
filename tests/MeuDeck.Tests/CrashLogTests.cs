using MeuDeck.Core.Logging;

namespace MeuDeck.Tests;

/// <summary>A última falha vai junto no diagnóstico que a pessoa copia para pedir ajuda.</summary>
public sealed class CrashLogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("meudeck-falhas-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Mostra_so_a_ultima_falha_com_a_data()
    {
        var crashes = new CrashLog(_folder);
        Assert.Null(crashes.ReadLast());

        crashes.Add(new InvalidOperationException("a primeira"));
        crashes.Add(new InvalidOperationException("a segunda\ncom duas linhas", new IOException("o motivo")));
        var last = crashes.ReadLast()!;
        Assert.StartsWith(DateTime.Now.ToString("yyyy-MM-dd'T'"), last);
        Assert.Contains("com duas linhas", last);
        Assert.Contains("o motivo", last);
        Assert.DoesNotContain("a primeira", last);
    }

    /// <summary>A pilha de chamadas pode ter centenas de linhas, e o texto vai para um pedido de ajuda.</summary>
    [Fact]
    public void Falha_comprida_vai_so_com_o_comeco()
    {
        var crashes = new CrashLog(_folder);
        crashes.Add(new InvalidOperationException(string.Join('\n', Enumerable.Range(0, 200))));
        Assert.Equal(20, crashes.ReadLast()!.Split('\n').Length);
    }

    [Fact]
    public void Arquivo_em_uso_ou_sem_sentido_nao_atrapalha_o_diagnostico()
    {
        var crashes = new CrashLog(_folder);
        Directory.CreateDirectory(Path.GetDirectoryName(crashes.Path)!);
        File.WriteAllText(crashes.Path, "qualquer coisa\n");
        Assert.Null(crashes.ReadLast());

        using var busy = File.Open(crashes.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        crashes.Add(new InvalidOperationException("sem lugar"));
        Assert.Null(crashes.ReadLast());
    }
}
