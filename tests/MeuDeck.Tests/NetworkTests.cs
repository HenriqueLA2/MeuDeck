using System.Net;
using System.Net.NetworkInformation;
using MeuDeck.Core.Network;
using MeuDeck.Core.Server;
using Microsoft.Extensions.Logging.Abstractions;

namespace MeuDeck.Tests;

public sealed class NetworkTests
{
    [Theory]
    [InlineData("192.168.0.77", true)]
    [InlineData("::ffff:192.168.0.77", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.1.77", false)]
    [InlineData("10.0.0.5", false)]
    [InlineData("203.0.113.9", false)]
    public async Task So_aceita_quem_esta_na_mesma_sub_rede(string remote, bool allowed)
    {
        await using var test = new TestRuntime(null, Lan("192.168.0.10"));
        Assert.Equal(allowed, test.Runtime.Lan.IsLocal(IPAddress.Parse(remote)));
    }

    [Theory]
    [InlineData("192.168.0.10", true)]
    [InlineData("localhost", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.0.11", false)]
    [InlineData("site-malicioso.example", false)]
    [InlineData("", false)]
    public async Task So_atende_pelo_endereco_do_proprio_pc(string host, bool allowed)
    {
        await using var test = new TestRuntime(null, Lan("192.168.0.10"));
        Assert.Equal(allowed, new HostPolicy(test.Runtime.Lan).IsAllowedHost(host));
    }

    [Fact]
    public void Sub_rede_respeita_a_mascara()
    {
        var address = new LanAddress(IPAddress.Parse("172.20.45.9"), 20, "Wi-Fi", true);
        Assert.Equal("172.20.32.0/20", address.Subnet.ToString());
        Assert.True(address.Subnet.Contains(IPAddress.Parse("172.20.47.255")));
        Assert.False(address.Subnet.Contains(IPAddress.Parse("172.20.48.0")));
    }

    [Fact]
    public void Prefere_a_rede_com_roteador_e_ignora_maquinas_virtuais()
    {
        var ranked = LanDiscovery.Rank(
        [
            (Lan("172.28.0.1", gateway: false), LanDiscovery.IsVirtual("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter")),
            (Lan("192.168.56.1", gateway: false), LanDiscovery.IsVirtual("Ethernet 3", "VirtualBox Host-Only Ethernet Adapter")),
            (Lan("192.168.137.1", gateway: false), LanDiscovery.IsVirtual("Conexão Local* 2", "Microsoft Wi-Fi Direct Virtual Adapter")),
            (Lan("192.168.0.10", gateway: true), LanDiscovery.IsVirtual("Wi-Fi", "Intel(R) Wi-Fi 6 AX200 160MHz")),
        ]);
        Assert.Equal(["192.168.0.10", "192.168.137.1"], ranked.Select(address => address.Address.ToString()));
    }

    [Fact]
    public void Aceita_a_placa_real_ligada_a_um_comutador_do_hyper_v()
    {
        var ranked = LanDiscovery.Rank(
            [(Lan("192.168.0.10", gateway: true), LanDiscovery.IsVirtual("vEthernet (Externo)", "Hyper-V Virtual Ethernet Adapter"))]);
        Assert.Single(ranked);
    }

    [Fact]
    public void Falha_ao_listar_as_redes_mantem_o_que_ja_se_sabia()
    {
        var fails = false;
        using var monitor = new LanMonitor(
            () => fails ? throw new NetworkInformationException() : [Lan("192.168.0.10")], NullLogger<LanMonitor>.Instance);
        fails = true;
        monitor.Refresh();
        Assert.Single(monitor.Addresses);
    }

    private static LanAddress Lan(string address, bool gateway = true) => new(IPAddress.Parse(address), 24, "Wi-Fi", gateway);
}
