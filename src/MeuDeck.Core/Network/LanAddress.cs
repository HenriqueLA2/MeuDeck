using System.Buffers.Binary;
using System.Net;

namespace MeuDeck.Core.Network;

/// <summary>Um endereço IPv4 deste PC em uma rede local.</summary>
public sealed record LanAddress(IPAddress Address, int PrefixLength, string AdapterName, bool HasGateway)
{
    /// <summary>A sub-rede do endereço: 192.168.0.10/24 vira 192.168.0.0/24.</summary>
    public IPNetwork Subnet { get; } = SubnetOf(Address, PrefixLength);

    private static IPNetwork SubnetOf(IPAddress address, int prefixLength)
    {
        var mask = prefixLength == 0 ? 0 : uint.MaxValue << (32 - prefixLength);
        var network = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()) & mask;
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, network);
        return new IPNetwork(new IPAddress(bytes), prefixLength);
    }
}
