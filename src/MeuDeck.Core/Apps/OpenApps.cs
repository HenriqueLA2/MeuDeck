using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Apps;

/// <summary>Acompanha quais aplicativos permitidos estão abertos, enquanto houver um celular vendo o painel.</summary>
public sealed class OpenApps(
    AllowedApps apps, IDesktopApps desktop, Func<bool> isWatched, TimeSpan interval, ILogger<OpenApps> logger) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private Task _running = Task.CompletedTask;
    private volatile IReadOnlySet<string> _ids = new HashSet<string>();
    private string? _lastProblem;

    public event Action? Changed;

    public bool IsOpen(string appId) => _ids.Contains(appId);

    public void Start() => _running = Task.Run(RunAsync);

    public void Refresh()
    {
        if (!isWatched()) return;
        lock (_gate)
        {
            var latest = Find();
            if (latest.SetEquals(_ids)) return;
            _ids = latest;
        }
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _running;
        _stop.Dispose();
    }

    private IReadOnlySet<string> Find()
    {
        if (apps.All.Count == 0) return new HashSet<string>();
        try
        {
            var found = desktop.FindOpen(apps.All);
            _lastProblem = null;
            return found;
        }
        catch (Exception ex)
        {
            // É só um enfeite da tecla: uma falha aqui não pode parar o acompanhamento nem encher o registro.
            if (_lastProblem != ex.Message) logger.LogWarning(ex, "Não foi possível ver quais aplicativos estão abertos.");
            _lastProblem = ex.Message;
            return _ids;
        }
    }

    private async Task RunAsync()
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token)) Refresh();
        }
        catch (OperationCanceledException)
        {
            // O app está fechando.
        }
    }
}
