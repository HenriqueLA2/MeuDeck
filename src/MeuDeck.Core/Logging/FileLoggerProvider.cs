using System.Text;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Logging;

/// <summary>Grava um arquivo de registro por dia e guarda as últimas linhas para o diagnóstico.</summary>
public sealed class FileLoggerProvider(string folder, TimeProvider time) : ILoggerProvider
{
    private const int FilesToKeep = 7;
    private const int LinesToKeep = 150;
    /// <summary>Muito além de um dia normal. Sem limite, um aparelho insistente na rede encheria o disco.</summary>
    private const long MaxBytesPerDay = 5 * 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly Queue<string> _recent = new();
    private StreamWriter? _writer;
    private DateOnly _day;
    private bool _closed;

    public IReadOnlyList<string> RecentLines
    {
        get
        {
            lock (_gate) return [.. _recent];
        }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName.Split('.')[^1]);

    /// <summary>Fecha o arquivo. O que chegar depois, durante o desligamento, é ignorado.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            _writer?.Dispose();
        }
    }

    private void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var now = time.GetLocalNow();
        var line = $"{now:HH:mm:ss.fff} {Label(level)} {category}: {message}";
        if (exception is not null) line += Environment.NewLine + exception;

        lock (_gate)
        {
            if (_closed) return;
            _recent.Enqueue(line);
            if (_recent.Count > LinesToKeep) _recent.Dequeue();
            try
            {
                var writer = WriterFor(DateOnly.FromDateTime(now.DateTime));
                if (writer.BaseStream.Length < MaxBytesPerDay) writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Sem disco para o registro, o app continua; as últimas linhas seguem na memória.
            }
        }
    }

    private StreamWriter WriterFor(DateOnly day)
    {
        if (_writer is not null && _day == day) return _writer;

        _writer?.Dispose();
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder, "meudeck-*.log").Order().SkipLast(FilesToKeep - 1)) File.Delete(old);

        var stream = new FileStream(
            Path.Combine(folder, $"meudeck-{day:yyyy-MM-dd}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };
        _day = day;
        return _writer;
    }

    private static string Label(LogLevel level) => level switch
    {
        LogLevel.Warning => "AVISO",
        LogLevel.Error or LogLevel.Critical => "ERRO ",
        _ => "INFO ",
    };

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            provider.Write(logLevel, category, formatter(state, exception), exception);
    }
}
