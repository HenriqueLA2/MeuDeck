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
        Assert.Equal(allowed, test.Runtime.Lan.CanConnect(IPAddress.Parse(remote)));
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
    public async Task Falha_ao_listar_as_redes_mantem_o_que_ja_se_sabia()
    {
        await using var test = new TestRuntime();
        var fails = false;
        using var monitor = new LanMonitor(
            () => fails ? throw new NetworkInformationException() : [Lan("192.168.0.10")], test.Runtime.Networks,
            NullLogger<LanMonitor>.Instance);
        fails = true;
        monitor.Refresh();
        Assert.Single(monitor.Addresses);
    }

    [Fact]
    public async Task Fora_das_redes_permitidas_so_o_proprio_pc_conecta()
    {
        var cafe = new LanNetwork("cafe", "Casa"); // mesmo nome da rede de casa, de propósito
        await using var test = new TestRuntime(null, Lan("192.168.0.10") with { Network = cafe });
        var lan = test.Runtime.Lan;
        var hosts = new HostPolicy(lan);

        Assert.False(lan.CanConnect(IPAddress.Parse("192.168.0.77")));
        Assert.False(hosts.IsAllowedHost("192.168.0.10"));
        Assert.Empty(lan.AllowedAddresses);
        Assert.True(lan.CanConnect(IPAddress.Loopback));

        test.Runtime.Networks.Allow(cafe);
        Assert.True(lan.CanConnect(IPAddress.Parse("192.168.0.77")));
        Assert.True(hosts.IsAllowedHost("192.168.0.10"));

        test.Runtime.Networks.Remove(cafe.Id);
        Assert.False(lan.CanConnect(IPAddress.Parse("192.168.0.77")));
    }

    [Fact]
    public async Task Rede_ainda_nao_reconhecida_conta_como_nao_permitida()
    {
        await using var test = new TestRuntime(null, Lan("192.168.0.10") with { Network = null });
        Assert.False(test.Runtime.Lan.CanConnect(IPAddress.Parse("192.168.0.77")));
    }

    [Fact]
    public async Task Permitir_uma_rede_nao_abre_a_outra_em_que_o_pc_tambem_esta()
    {
        var guests = new LanNetwork("visitas", "Visitas");
        await using var test = new TestRuntime(
            null, Lan("192.168.0.10"), Lan("10.0.0.10") with { Network = guests });
        Assert.True(test.Runtime.Lan.CanConnect(IPAddress.Parse("192.168.0.77")));
        Assert.False(test.Runtime.Lan.CanConnect(IPAddress.Parse("10.0.0.77")));
    }

    /// <summary>O roteador deu outro endereço ao PC: o link do celular aponta para onde não há mais ninguém.</summary>
    [Fact]
    public async Task Celular_com_o_endereco_antigo_do_pc_e_anunciado_uma_vez_so()
    {
        await using var test = new TestRuntime(null, Lan("192.168.0.10"));
        var devices = test.Runtime.Devices;
        var route = test.Runtime.Routes.Of(IPAddress.Parse("192.168.0.10"));
        var (phone, _) = devices.Register("SM-S911B, Android 15", route);
        devices.Register("Sem rota conhecida");
        Assert.Empty(devices.TakeLost());

        test.Addresses = [Lan("192.168.0.77")];
        test.Runtime.Lan.Refresh();
        Assert.True(test.Runtime.Routes.IsLost(devices.Devices[0]));
        Assert.Empty(devices.TakeLost()); // pode ser só a rede voltando
        Assert.Equal([phone.Id], devices.TakeLost().Select(lost => lost.Id));
        Assert.Empty(devices.TakeLost());
        Assert.Empty(devices.TakeLost());
        await using var reopened = new TestRuntime(test.Folder, Lan("192.168.0.77"));
        Assert.Empty(reopened.Runtime.Devices.TakeLost());
        Assert.Empty(reopened.Runtime.Devices.TakeLost());
    }

    [Fact]
    public async Task Endereco_que_some_por_segundos_ou_notebook_em_outra_rede_nao_vira_aviso()
    {
        var work = new LanNetwork("trabalho", "Trabalho");
        await using var test = new TestRuntime(null, Lan("192.168.0.10"));
        test.Runtime.Networks.Allow(work);
        var devices = test.Runtime.Devices;
        devices.Register("Celular", test.Runtime.Routes.Of(IPAddress.Parse("192.168.0.10")));

        var atWork = new[] { Lan("10.0.0.5") with { Network = work } };
        foreach (var addresses in new[] { [Lan("192.168.0.77")], [Lan("192.168.0.10")], [Lan("192.168.0.77")], [], atWork, atWork })
        {
            test.Addresses = addresses;
            test.Runtime.Lan.Refresh();
            Assert.Empty(devices.TakeLost());
        }
        // Com o cabo e o Wi-Fi ligados na mesma rede, basta um dos dois endereços continuar lá.
        test.Addresses = [Lan("192.168.0.77"), Lan("192.168.0.10")];
        test.Runtime.Lan.Refresh();
        Assert.False(test.Runtime.Routes.IsLost(devices.Devices[0]));
    }

    [Fact]
    public async Task Celular_que_le_o_codigo_de_novo_toma_o_lugar_do_cadastro_antigo()
    {
        await using var test = new TestRuntime(null, Lan("192.168.0.10"));
        var devices = test.Runtime.Devices;
        var old = test.Runtime.Routes.Of(IPAddress.Parse("192.168.0.10"));
        var first = devices.Register("SM-S911B, Android 15", old).Device.Id;
        var other = devices.Register("Pixel 8, Android 16", old).Device.Id;

        // Dois aparelhos do mesmo modelo no endereço atual são dois celulares, e não um repetido.
        var twin = devices.Register("SM-S911B, Android 15", old).Device.Id;
        Assert.Equal([first, other, twin], devices.Devices.Select(device => device.Id));

        test.Addresses = [Lan("192.168.0.77")];
        test.Runtime.Lan.Refresh();
        var again = devices.Register("SM-S911B, Android 16", test.Runtime.Routes.Of(IPAddress.Parse("192.168.0.77"))).Device.Id;
        Assert.Equal(3, devices.Devices.Count);
        Assert.Single(new[] { first, twin }, id => devices.Devices.Any(device => device.Id == id));
        Assert.Contains(devices.Devices, device => device.Id == other);
        Assert.Contains(devices.Devices, device => device.Id == again);
    }

    private static LanAddress Lan(string address, bool gateway = true) =>
        new(IPAddress.Parse(address), 24, "Wi-Fi", gateway, TestRuntime.Home);
}
