using System.Globalization;

namespace MeuDeck.Core.Logging;

/// <summary>
/// As falhas que o programa não esperava, em um arquivo à parte do registro: uma delas pode acontecer antes de ele abrir.
/// </summary>
public sealed class CrashLog(string folder)
{
    /// <summary>O começo da falha diz onde foi. O resto é repetição.</summary>
    private const int MaxLines = 20;
    /// <summary>Como 2027-01-02T15:04:05, em qualquer idioma.</summary>
    private const string TimeFormat = "s";

    public string Path { get; } = System.IO.Path.Combine(folder, "logs", "falhas.txt");

    public void Add(Exception exception)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.AppendAllText(Path, $"{DateTime.Now.ToString(TimeFormat, CultureInfo.InvariantCulture)} {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem onde gravar, resta a mensagem na tela.
        }
    }

    /// <summary>A mais recente, com a data, ou nulo se nunca houve uma.</summary>
    public string? ReadLast()
    {
        try
        {
            if (!File.Exists(Path)) return null;
            var lines = File.ReadAllLines(Path);
            var start = Array.FindLastIndex(lines, StartsCrash);
            return start < 0 ? null : string.Join(Environment.NewLine, lines.Skip(start).Take(MaxLines)).TrimEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool StartsCrash(string line) =>
        DateTime.TryParseExact(line.Split(' ')[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
