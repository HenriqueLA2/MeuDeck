using System.Text.Json.Nodes;
using MeuDeck.Core.Logging;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MeuDeck.Tests;

public sealed class SecurityTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 30)]
    [InlineData(6, 60)]
    [InlineData(7, 300)]
    [InlineData(8, 900)]
    [InlineData(500, 900)]
    public void Espera_cresce_com_os_erros_e_para_em_15_minutos(int failures, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PinLockoutPolicy.GetWait(failures));

    [Fact]
    public async Task Pin_certo_durante_o_bloqueio_nao_entra()
    {
        await using var test = new TestRuntime();
        var pairing = test.Runtime.Pairing;
        for (var i = 0; i < 5; i++) pairing.TryPair(WrongPin(pairing.Pin), "x");

        Assert.IsType<PairingResult.Locked>(pairing.TryPair(pairing.Pin, "x"));
        test.Time.Advance(TimeSpan.FromSeconds(31));
        Assert.IsType<PairingResult.Paired>(pairing.TryPair(pairing.Pin, "x"));
    }

    [Fact]
    public async Task Avisa_quantas_tentativas_restam()
    {
        await using var test = new TestRuntime();
        var pairing = test.Runtime.Pairing;
        var left = Enumerable.Range(0, 4)
            .Select(_ => Assert.IsType<PairingResult.WrongPin>(pairing.TryPair(WrongPin(pairing.Pin), "x")).AttemptsLeft);

        Assert.Equal([4, 3, 2, 1], left);
        Assert.IsType<PairingResult.Locked>(pairing.TryPair(WrongPin(pairing.Pin), "x"));
    }

    /// <summary>Com a janela fechada, é por estes avisos que o dono do PC fica sabendo.</summary>
    [Fact]
    public async Task Avisa_uma_vez_quando_um_celular_entra_e_quando_os_erros_bloqueiam()
    {
        await using var test = new TestRuntime();
        var pairing = test.Runtime.Pairing;
        List<string> news = [];
        pairing.Paired += device => news.Add($"entrou {device.Name}");
        pairing.LockedOut += wait => news.Add($"bloqueio de {wait.TotalSeconds} s");

        for (var i = 0; i < 4; i++) pairing.TryPair(WrongPin(pairing.Pin), "x");
        Assert.Empty(news);
        for (var i = 0; i < 10; i++) pairing.TryPair(WrongPin(pairing.Pin), "x"); // insistir durante o bloqueio não conta
        test.Time.Advance(TimeSpan.FromSeconds(31));
        pairing.TryPair(pairing.Pin, "Meu celular");
        Assert.Equal(["bloqueio de 30 s", "entrou Meu celular"], news);
    }

    [Fact]
    public void Registro_para_de_crescer_mas_o_diagnostico_continua_em_dia()
    {
        var folder = Directory.CreateTempSubdirectory("meudeck-registro-").FullName;
        try
        {
            using var log = new FileLoggerProvider(folder, TimeProvider.System);
            var logger = log.CreateLogger("Teste");
            var line = new string('x', 10_000);
            for (var i = 0; i < 1000; i++) logger.LogWarning("{Texto} {Numero}", line, i);

            Assert.InRange(new FileInfo(Assert.Single(Directory.GetFiles(folder))).Length, 5_000_000, 5_300_000);
            Assert.EndsWith(" 999", log.RecentLines[^1]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Tentativas_simultaneas_nao_driblam_o_limite()
    {
        const int rounds = 3000;
        const int attackers = 4;
        await using var test = new TestRuntime();
        var store = new SecurityStore(
            Path.Combine(test.Folder, "disputa.json"), new ReversingProtector(), NullLogger<SecurityStore>.Instance);
        var devices = new DeviceRegistry(store, test.Time);
        var wrong = WrongPin(store.Pin);
        PairingService pairing = null!;
        var evaluatedTooMany = 0;

        // A cada rodada, todos largam juntos quando só falta um erro para o bloqueio.
        using var gate = new Barrier(attackers + 1);
        var threads = Enumerable.Range(0, attackers).Select(_ => new Thread(() =>
        {
            for (var round = 0; round < rounds; round++)
            {
                gate.SignalAndWait();
                pairing.TryPair(wrong, "x");
                gate.SignalAndWait();
            }
        })).ToList();
        threads.ForEach(thread => thread.Start());
        for (var round = 0; round < rounds; round++)
        {
            pairing = new PairingService(store, devices, test.Time, NullLogger<PairingService>.Instance);
            for (var i = 0; i < PinLockoutPolicy.FreeAttempts; i++) pairing.TryPair(wrong, "x");
            gate.SignalAndWait();
            gate.SignalAndWait();
            // A espera cresce a cada PIN avaliado: mais de 30 segundos quer dizer que dois passaram juntos.
            if (pairing.LockedFor > TimeSpan.FromSeconds(30)) evaluatedTooMany++;
        }
        threads.ForEach(thread => thread.Join());

        Assert.Equal(0, evaluatedTooMany);
    }

    [Fact]
    public async Task Novo_pin_encerra_o_bloqueio_e_invalida_o_antigo()
    {
        await using var test = new TestRuntime();
        var pairing = test.Runtime.Pairing;
        var old = pairing.Pin;
        for (var i = 0; i < 5; i++) pairing.TryPair(WrongPin(old), "x");

        while (pairing.Pin == old) pairing.RenewPin();

        Assert.Equal(TimeSpan.Zero, pairing.LockedFor);
        Assert.IsType<PairingResult.WrongPin>(pairing.TryPair(old, "x"));
        Assert.IsType<PairingResult.Paired>(pairing.TryPair(pairing.Pin, "x"));
    }

    [Fact]
    public async Task Chave_so_vale_para_quem_foi_autorizado_e_ate_ser_revogada()
    {
        await using var test = new TestRuntime();
        var devices = test.Runtime.Devices;
        var (device, token) = devices.Register("Meu celular");

        Assert.Equal(device.Id, devices.Authenticate(token)?.Id);
        Assert.Null(devices.Authenticate(token + "x"));
        Assert.Null(devices.Authenticate(""));
        Assert.Null(devices.Authenticate(device.TokenHash));
        devices.Revoke(device.Id);
        Assert.Null(devices.Authenticate(token));
    }

    [Fact]
    public async Task Pin_e_celulares_sobrevivem_a_reinicios_e_nao_ficam_legiveis_no_disco()
    {
        await using var first = new TestRuntime();
        var pin = first.Runtime.Pairing.Pin;
        var (_, token) = first.Runtime.Devices.Register("Meu celular");
        var saved = File.ReadAllText(Path.Combine(first.Folder, "security.json"));

        Assert.DoesNotContain(pin, saved);
        Assert.DoesNotContain(token, saved);
        await using var second = new TestRuntime(first.Folder);
        Assert.Equal(pin, second.Runtime.Pairing.Pin);
        Assert.NotNull(second.Runtime.Devices.Authenticate(token));
    }

    [Fact]
    public async Task Arquivo_de_versao_anterior_mantem_o_pin_e_os_celulares()
    {
        await using var first = new TestRuntime();
        var pin = first.Runtime.Pairing.Pin;
        var (_, token) = first.Runtime.Devices.Register("Meu celular");
        var path = Path.Combine(first.Folder, "security.json");
        var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        saved.Remove("networks"); // até a 0.2.0, o arquivo não tinha redes
        File.WriteAllText(path, saved.ToJsonString());

        await using var second = new TestRuntime(first.Folder);
        Assert.Equal(pin, second.Runtime.Pairing.Pin);
        Assert.NotNull(second.Runtime.Devices.Authenticate(token));
        Assert.Empty(Directory.GetFiles(first.Folder, "security.json.damaged-*"));
    }

    [Fact]
    public async Task Nome_do_celular_e_limpo_e_limitado()
    {
        await using var test = new TestRuntime();
        Assert.Equal("Celular", test.Runtime.Devices.Register(" \n\t ").Device.Name);
        Assert.Equal("linha1linha2", test.Runtime.Devices.Register("linha1\r\nlinha2").Device.Name);
        Assert.Equal(60, test.Runtime.Devices.Register(new string('a', 500)).Device.Name.Length);
    }

    private static string WrongPin(string pin) => pin == "000000" ? "000001" : "000000";
}
