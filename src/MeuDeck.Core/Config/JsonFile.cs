using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Config;

/// <summary>
/// Lê e grava um arquivo JSON sem risco de perder dados: a gravação passa por um arquivo
/// temporário, e a versão anterior fica guardada em ".bak".
/// </summary>
internal sealed class JsonFile<T>(string path, ILogger logger) where T : class
{
    private string BackupPath => path + ".bak";

    public T? Load()
    {
        if (TryRead(path, out var current)) return current;

        if (File.Exists(path)) KeepDamagedCopy();

        if (TryRead(BackupPath, out var backup))
        {
            logger.LogWarning("{Arquivo} foi recuperado da cópia de segurança.", Path.GetFileName(path));
            return backup;
        }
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

    private bool TryRead(string file, out T? value)
    {
        value = null;
        if (!File.Exists(file)) return false;
        try
        {
            using var stream = File.OpenRead(file);
            value = JsonSerializer.Deserialize<T>(stream, DeckJson.File);
            return value is not null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger.LogError(ex, "Não foi possível ler {Arquivo}.", Path.GetFileName(file));
            return false;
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
        catch (IOException ex)
        {
            logger.LogError(ex, "Não foi possível guardar o arquivo ilegível.");
        }
    }
}
