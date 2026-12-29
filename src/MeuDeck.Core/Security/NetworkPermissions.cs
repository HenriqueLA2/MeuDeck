using MeuDeck.Core.Network;

namespace MeuDeck.Core.Security;

/// <summary>
/// Redes em que a pessoa permitiu usar o MeuDeck. Em qualquer outra, como o Wi-Fi de um café, o
/// servidor atende só ao próprio PC. Uma rede ainda não reconhecida conta como não permitida.
/// </summary>
public sealed class NetworkPermissions(SecurityStore store)
{
    public IReadOnlyList<LanNetwork> Allowed => store.Networks;

    public event Action? Changed;

    public bool IsAllowed(LanNetwork? network) => network is not null && Allowed.Any(allowed => allowed.Id == network.Id);

    public void Allow(LanNetwork network)
    {
        store.SetNetworks(networks => [.. networks.Where(known => known.Id != network.Id), network]);
        Changed?.Invoke();
    }

    public void Remove(string id)
    {
        store.SetNetworks(networks => [.. networks.Where(known => known.Id != id)]);
        Changed?.Invoke();
    }
}
