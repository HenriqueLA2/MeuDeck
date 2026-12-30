namespace MeuDeck.App.Platform;

/// <summary>As APIs do Explorador de Arquivos pedem uma thread própria, do tipo STA.</summary>
internal static class StaThread
{
    public static Task<T> Run<T>(Func<T> work)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                result.SetResult(work());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        }) { IsBackground = true, Name = "Explorador" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }
}
