using System.Net;
using MeuDeck.Core.Security;

namespace MeuDeck.Core.Network;

/// <summary>Por onde um celular chega ao PC. É o que está no link dele.</summary>
/// <param name="Address">Endereço e porta do PC, como em 192.168.0.10:8443.</param>
/// <param name="Network">Identificador da rede; ver <see cref="LanNetwork"/>.</param>
/// <param name="IsWarned">A pessoa já soube que este endereço deixou de existir.</param>
public sealed record PhoneRoute(string Address, string Network, bool IsWarned = false);

/// <summary>
/// Compara o endereço que cada celular conhece com os que o PC tem agora. O roteador pode dar outro ao PC, e aí o
/// link do celular para de funcionar sem que nenhum dos dois lados tenha um erro para mostrar.
/// </summary>
public sealed class PhoneRoutes(LanMonitor lan, SecurityStore store)
{
    /// <summary>A rota de quem conectou por este endereço do PC. Nula se foi o próprio PC.</summary>
    public PhoneRoute? Of(IPAddress? local) =>
        lan.AllowedAddresses.FirstOrDefault(own => own.Address.Equals(local)) is { Network: { } network } address
            ? new PhoneRoute(Format(address), network.Id)
            : null;

    /// <summary>O PC está na rede deste celular, mas não responde mais no endereço que ele conhece.</summary>
    public bool IsLost(PairedDevice device)
    {
        if (device.Route is not { } route) return false;
        var here = lan.AllowedAddresses.Where(own => own.Network?.Id == route.Network).ToList();
        return here.Count > 0 && here.TrueForAll(own => Format(own) != route.Address);
    }

    private string Format(LanAddress own) => $"{own.Address}:{store.Port}";
}
