using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MeuDeck.Core.Certificates;

namespace MeuDeck.Core.Network;

/// <summary>Descobre em quais redes locais o PC está, com a mais provável primeiro.</summary>
public static class LanDiscovery
{
    /// <summary>Redes internas de máquinas virtuais e VPNs, onde o celular nunca está.</summary>
    private static readonly string[] VirtualAdapterMarks =
    [
        "vEthernet", "Hyper-V", "WSL", "VirtualBox", "VMware", "Docker", "TAP-", "TUN", "WireGuard",
        "OpenVPN", "ZeroTier", "Tailscale", "Hamachi", "Radmin", "Bluetooth",
    ];

    /// <param name="identify">Diz em qual rede uma placa está; isso depende do sistema operacional.</param>
    public static IReadOnlyList<LanAddress> GetAddresses(Func<NetworkInterface, LanNetwork?> identify)
    {
        var found = new List<(LanAddress Address, bool IsVirtual)>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up) continue;
            if (adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            var properties = adapter.GetIPProperties();
            var hasGateway = properties.GatewayAddresses.Any(gateway =>
                gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any));
            var isVirtual = IsVirtual(adapter.Name, adapter.Description);
            var network = identify(adapter);

            found.AddRange(properties.UnicastAddresses
                .Where(unicast => unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                .Where(unicast => LocalCertificateAuthority.CanCertify(unicast.Address))
                .Select(unicast => (new LanAddress(unicast.Address, unicast.PrefixLength, adapter.Name, hasGateway, network), isVirtual)));
        }
        return Rank(found);
    }

    internal static bool IsVirtual(string name, string description) =>
        VirtualAdapterMarks.Any(mark =>
            name.Contains(mark, StringComparison.OrdinalIgnoreCase)
            || description.Contains(mark, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Um adaptador virtual só interessa se tiver roteador: é o caso do Hyper-V quando a própria
    /// placa de rede do PC está ligada a um comutador virtual.
    /// </summary>
    internal static IReadOnlyList<LanAddress> Rank(IEnumerable<(LanAddress Address, bool IsVirtual)> found) =>
    [
        .. found
            .Where(item => item.Address.HasGateway || !item.IsVirtual)
            .OrderByDescending(item => item.Address.HasGateway)
            .ThenBy(item => item.IsVirtual)
            .Select(item => item.Address),
    ];
}
