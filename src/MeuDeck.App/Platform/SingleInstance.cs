namespace MeuDeck.App.Platform;

/// <summary>
/// Garante um só MeuDeck por usuário. Abrir a mesma versão de novo apenas mostra a janela; abrir
/// outra versão fecha a que estava rodando e assume o lugar dela.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string Name = @"Local\MeuDeck";
    private const string CloseEventName = Name + ".Close";
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(15);

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showRequest;
    private readonly EventWaitHandle _closeRequest;
    private readonly List<RegisteredWaitHandle> _listeners = [];

    private SingleInstance(Mutex mutex, string version)
    {
        _mutex = mutex;
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName(version));
        _closeRequest = new EventWaitHandle(false, EventResetMode.AutoReset, CloseEventName);
    }

    /// <summary>Devolve nulo se este processo deve encerrar e deixar o que já está aberto.</summary>
    /// <param name="showOther">Falso quando ninguém pediu para ver nada: foi o Windows que abriu o app.</param>
    public static SingleInstance? TryAcquire(string version, bool showOther)
    {
        var mutex = new Mutex(initiallyOwned: true, Name, out var isFirst);
        if (isFirst || (showOther && TryReplace(mutex, version))) return new SingleInstance(mutex, version);

        mutex.Dispose();
        return null;
    }

    public void OnShowRequested(Action show) => Listen(_showRequest, show);

    public void OnCloseRequested(Action close) => Listen(_closeRequest, close);

    public void Dispose()
    {
        foreach (var listener in _listeners) listener.Unregister(null);
        _showRequest.Dispose();
        _closeRequest.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    private static string ShowEventName(string version) => $"{Name}.Show.{version}";

    private static bool TryReplace(Mutex mutex, string version)
    {
        if (TrySignal(ShowEventName(version))) return false;
        if (TrySignal(CloseEventName) && WaitForRelease(mutex)) return true;

        MessageBox.Show(
            "Outra versão do MeuDeck está aberta.\n\nClique com o botão direito no ícone dela, ao lado do relógio, "
            + "escolha Sair e abra esta de novo.",
            "MeuDeck", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    private static bool TrySignal(string eventName)
    {
        if (!EventWaitHandle.TryOpenExisting(eventName, out var request)) return false;
        using (request) return request.Set();
    }

    private static bool WaitForRelease(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(CloseTimeout);
        }
        catch (AbandonedMutexException)
        {
            return true; // o outro processo terminou sem se despedir
        }
    }

    private void Listen(EventWaitHandle request, Action action) =>
        _listeners.Add(ThreadPool.RegisterWaitForSingleObject(request, (_, _) => action(), null, Timeout.Infinite, false));
}
