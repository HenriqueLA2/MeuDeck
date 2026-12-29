using MeuDeck.Core.Security;

namespace MeuDeck.Core.Obs;

/// <summary>
/// De onde vêm a porta e a senha do OBS. O normal é ler do próprio OBS; digitar serve para casos fora
/// do comum, como o OBS em modo portátil, que guarda a configuração em outra pasta.
/// </summary>
public sealed class ObsConfiguration(SecurityStore store, Func<ObsSettings> readFromObs)
{
    /// <summary>O que a pessoa digitou, ou nulo no modo automático.</summary>
    public ObsSettings.Ready? Manual => store.ManualObs;

    public event Action? Changed;

    public ObsSettings Read() => Manual ?? readFromObs();

    public void SetManual(ObsSettings.Ready? settings)
    {
        store.SetManualObs(settings);
        Changed?.Invoke();
    }
}
