using System.Runtime.InteropServices;
using MeuDeck.Core.Network;
using Windows.Win32.Networking.NetworkListManager;

namespace MeuDeck.App.Platform;

/// <summary>
/// Diz em qual rede cada placa está, com o identificador que o Windows guarda para lembrar se ela é
/// pública ou privada. O nome do Wi-Fi não serviria: qualquer um pode criar outro igual.
/// </summary>
internal static class WindowsNetworks
{
    public static IReadOnlyList<LanAddress> GetAddresses()
    {
        var networks = ReadConnected();
        return LanDiscovery.GetAddresses(adapter =>
            Guid.TryParse(adapter.Id, out var id) ? networks.GetValueOrDefault(id) : null);
    }

    /// <summary>Rede de cada placa conectada. Se o Windows não responder, nenhuma é reconhecida.</summary>
    private static unsafe Dictionary<Guid, LanNetwork> ReadConnected()
    {
        var networks = new Dictionary<Guid, LanNetwork>();
        try
        {
            var connections = ((INetworkListManager)new NetworkListManager()).GetNetworkConnections();
            var item = new INetworkConnection[1];
            while (true)
            {
                uint count;
                connections.Next(1, item, &count);
                if (count == 0) return networks;

                var network = item[0].GetNetwork();
                var id = network.GetNetworkId().ToString();
                networks[item[0].GetAdapterId()] = new LanNetwork(id, ComText.Take(network.GetName()) ?? id);
            }
        }
        catch (COMException)
        {
            return networks;
        }
    }
}
