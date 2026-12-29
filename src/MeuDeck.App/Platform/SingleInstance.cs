namespace MeuDeck.App.Platform;

/// <summary>Garante um só MeuDeck por usuário. Abrir de novo apenas mostra a janela do que já roda.</summary>
internal sealed class SingleInstance : IDisposable
{
    private const string Name = @"Local\MeuDeck";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showRequest;
    private RegisteredWaitHandle? _listener;

    private SingleInstance(Mutex mutex, EventWaitHandle showRequest) => (_mutex, _showRequest) = (mutex, showRequest);

    /// <summary>Devolve nulo, depois de avisar o outro processo, se o MeuDeck já estiver aberto.</summary>
    public static SingleInstance? TryAcquire()
    {
        var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".Show");
        var mutex = new Mutex(initiallyOwned: true, Name, out var isFirst);
        if (isFirst) return new SingleInstance(mutex, showRequest);

        showRequest.Set();
        showRequest.Dispose();
        mutex.Dispose();
        return null;
    }

    public void OnShowRequested(Action show) =>
        _listener = ThreadPool.RegisterWaitForSingleObject(_showRequest, (_, _) => show(), null, Timeout.Infinite, false);

    public void Dispose()
    {
        _listener?.Unregister(null);
        _showRequest.Dispose();
        _mutex.Dispose();
    }
}
