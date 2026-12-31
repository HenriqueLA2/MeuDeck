using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Config;

/// <summary>
/// Lê e grava um arquivo JSON sem risco de perder dados: a gravação passa por um arquivo temporário, e a versão
/// anterior fica guardada em ".bak".
/// <para>
/// Só é estragado o que foi lido e não faz sentido. Um arquivo que outro programa está usando, ou gravado por um
/// MeuDeck mais novo, está bom: a leitura falha com <see cref="DataFileException"/> e nada é gravado por cima.
/// </para>
/// </summary>
/// <param name="version">Versão mais nova do formato que este programa entende. No arquivo, ela fica em "version".</param>
internal sealed class JsonFile<T>(string path, int version, ILogger logger) where T : class
{
    /// <summary>Quase 4 segundos ao todo: ao ligar o PC, antivírus e indexadores leem tudo de uma vez.</summary>
    private static readonly int[] ReadRetries = [50, 100, 200, 400, 800, 1000, 1200];
    private static readonly JsonDocumentOptions Tolerant = new()
    {
        AllowTrailingCommas = DeckJson.File.AllowTrailingCommas, CommentHandling = DeckJson.File.ReadCommentHandling,
    };

    private string BackupPath => path + ".bak";

    private string Name => Path.GetFileName(path);

    /// <summary>O que a leitura precisou deixar para trás, em uma frase para a pessoa; nulo se correu tudo bem.</summary>
    public string? Loss { get; private set; }

    /// <summary>Confere só a versão, sem abrir nem mudar nada.</summary>
    /// <exception cref="DataFileException">O arquivo é de uma versão mais nova ou está em uso.</exception>
    public void RefuseNewer()
    {
        if (ReadWithRetry(path) is not { } content) return;
        try
        {
            using var document = JsonDocument.Parse(content, Tolerant);
            RefuseNewer(document.RootElement);
        }
        catch (JsonException)
        {
            // Estragado: quem abrir de verdade resolve com a cópia.
        }
    }

    /// <summary>Nulo se o arquivo ainda não existe ou se nem a cópia dele se salvou.</summary>
    public T? Load()
    {
        if (TryRead(path, out var current)) return current;

        var wasDamaged = File.Exists(path);
        if (wasDamaged) KeepDamagedCopy();
        if (TryRead(BackupPath, out var backup))
        {
            logger.LogWarning("{Arquivo} foi recuperado da cópia de segurança.", Name);
            Loss = $"O arquivo {Name} estava estragado, e o MeuDeck usou a cópia anterior. A última mudança pode ter se perdido.";
            return backup;
        }
        if (wasDamaged)
            Loss = $"O arquivo {Name} estava estragado, e o MeuDeck começou um novo. O antigo está guardado na pasta de dados.";
        return null;
    }

    public void Save(T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, DeckJson.File);
            stream.Flush(flushToDisk: true);
        }
        ReplaceWithRetry(temporary);
    }

    /// <summary>Antivírus e indexadores podem segurar o arquivo por alguns milissegundos.</summary>
    private void ReplaceWithRetry(string temporary)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path)) File.Replace(temporary, path, BackupPath);
                else File.Move(temporary, path);
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(attempt * 40);
            }
        }
    }

    /// <returns>Falso se o arquivo não existe ou está estragado.</returns>
    private bool TryRead(string file, out T? value)
    {
        value = null;
        if (ReadWithRetry(file) is not { } content) return false;
        try
        {
            using var document = JsonDocument.Parse(content, Tolerant);
            RefuseNewer(document.RootElement);
            value = document.Deserialize<T>(DeckJson.File);
            return value is not null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            logger.LogError(ex, "{Arquivo} está estragado.", Path.GetFileName(file));
            return false;
        }
    }

    /// <summary>Uma versão mais nova pode ter guardado aqui o que esta não conhece, e apagaria ao gravar.</summary>
    private void RefuseNewer(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var found)) return;
        if (found.ValueKind != JsonValueKind.Number || !found.TryGetInt32(out var saved) || saved <= version) return;
        throw new DataFileException(
            "O seu painel foi guardado por uma versão mais nova do MeuDeck. Abra a versão mais nova, ou baixe a última na página do projeto.",
            canRetry: false);
    }

    /// <returns>Nulo se o arquivo não existe.</returns>
    private byte[]? ReadWithRetry(string file)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == ReadRetries.Length)
                {
                    logger.LogError(ex, "{Arquivo} continua em uso por outro programa.", Path.GetFileName(file));
                    throw new DataFileException(
                        $"Outro programa está usando o arquivo {Path.GetFileName(file)} do MeuDeck. Espere um pouco e tente de novo.",
                        canRetry: true, ex);
                }
                Thread.Sleep(ReadRetries[attempt]);
            }
        }
    }

    private void KeepDamagedCopy()
    {
        var copy = $"{path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}";
        try
        {
            File.Copy(path, copy, overwrite: true);
            logger.LogWarning("O arquivo ilegível foi guardado como {Copia}.", Path.GetFileName(copy));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Não foi possível guardar o arquivo ilegível.");
        }
    }
}
