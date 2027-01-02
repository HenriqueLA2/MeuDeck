namespace MeuDeck.Core.Config;

/// <summary>Grava um arquivo inteiro, ou deixa o de antes como estava.</summary>
internal static class SafeFile
{
    /// <summary>Passa por um arquivo temporário: uma queda de energia no meio não deixa o arquivo pela metade.</summary>
    /// <exception cref="IOException">O disco não aceitou.</exception>
    public static void Write(string path, byte[] content)
    {
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeleteQuietly(temporary); // com o disco cheio, a metade gravada só tomaria mais lugar
            throw;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // O erro que importa é o da gravação.
        }
    }
}
