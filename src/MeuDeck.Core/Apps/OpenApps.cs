using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Apps;

/// <summary>Quais aplicativos permitidos estão abertos. O Windows não avisa quando isso muda: é preciso conferir.</summary>
public sealed class OpenApps(AllowedApps apps, IDesktopApps desktop, ILogger<OpenApps> logger)
{
    private readonly Lock _gate = new();
    private volatile IReadOnlySet<string> _ids = new HashSet<string>();
    private string? _lastProblem;

    public event Action? Changed;

    public bool IsOpen(string appId) => _ids.Contains(appId);

    public void Refresh()
    {
        lock (_gate)
        {
            var latest = Find();
            if (latest.SetEquals(_ids)) return;
            _ids = latest;
        }
        Changed?.Invoke();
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
}
