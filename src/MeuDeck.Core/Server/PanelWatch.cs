using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Server;

/// <summary>
/// Confere de tempos em tempos o que o Windows não avisa que mudou, como as janelas abertas e o volume. Só trabalha
/// enquanto houver um celular vendo o painel.
/// </summary>
internal sealed class PanelWatch(Func<bool> isWatched, TimeSpan interval, Action check, ILogger<PanelWatch> logger) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Task _running = Task.CompletedTask;
    private string? _lastProblem;

    public void Start() => _running = Task.Run(RunAsync);

    /// <summary>Confere agora, sem segurar quem pediu.</summary>
    public void CheckNow() => Task.Run(Check);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _running;
        _stop.Dispose();
    }

    private void Check()
    {
        if (!isWatched()) return;
        try
        {
            check();
            _lastProblem = null;
        }
        catch (Exception ex)
        {
            // Ninguém espera pela conferência, e uma falha não pode parar as próximas nem encher o registro.
            if (_lastProblem != ex.Message) logger.LogWarning(ex, "Não foi possível conferir o que mudou no Windows.");
            _lastProblem = ex.Message;
        }
    }

    private async Task RunAsync()
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token)) Check();
        }
        catch (OperationCanceledException)
        {
            // O app está fechando.
        }
    }
}
