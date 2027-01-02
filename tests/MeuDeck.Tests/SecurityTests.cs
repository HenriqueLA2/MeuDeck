using System.Text.Json.Nodes;
using MeuDeck.Core.Logging;
using MeuDeck.Core.Network;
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
        using var store = new SecurityStore(
            Path.Combine(test.Folder, "disputa.json"), new ReversingProtector(), test.Time, NullLogger<SecurityStore>.Instance);
        var devices = new DeviceRegistry(store, test.Runtime.Routes, test.Time, _ => false);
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

        pairing.RenewPin();

        Assert.Equal(TimeSpan.Zero, pairing.LockedFor);
        Assert.IsType<PairingResult.WrongPin>(pairing.TryPair(old, "x"));
        Assert.IsType<PairingResult.Paired>(pairing.TryPair(pairing.Pin, "x"));
    }

    /// <summary>O endereço do QR code, com o PIN, fica no histórico do navegador de quem o leu.</summary>
    [Fact]
    public async Task Celular_removido_nao_volta_com_o_pin_antigo_e_os_outros_continuam()
    {
        await using var test = new TestRuntime();
        var (pairing, devices) = (test.Runtime.Pairing, test.Runtime.Devices);
        var old = pairing.Pin;
        var removed = Assert.IsType<PairingResult.Paired>(pairing.TryPair(old, "Visita"));
        var other = Assert.IsType<PairingResult.Paired>(pairing.TryPair(old, "Da casa"));

        pairing.Remove(removed.Device.Id);

        Assert.IsType<PairingResult.WrongPin>(pairing.TryPair(old, "Visita"));
        Assert.Null(devices.Authenticate(removed.Token));
        Assert.Equal(other.Device.Id, devices.Authenticate(other.Token)?.Id);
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
        // Invertido, "Celular do gpj.exe" apareceria como "Celular do exe.jpg" na janela e nos avisos do PC.
        Assert.Equal("Celular do gpj.exe", test.Runtime.Devices.Register("Celular do \u202Egpj.exe\u200B").Device.Name);
        Assert.Equal("Celular", test.Runtime.Devices.Register("\u200B\u200D\u2066").Device.Name);
        Assert.Equal("Família 👨‍👩‍👧", test.Runtime.Devices.Register("Família 👨‍👩‍👧").Device.Name);
    }

    /// <summary>O disco cheio não pode deixar um celular removido com acesso, nem um novo do lado de fora.</summary>
    [Fact]
    public async Task Disco_cheio_nao_impede_remover_nem_autorizar_e_a_gravacao_acontece_depois()
    {
        await using var first = new TestRuntime();
        var devices = first.Runtime.Devices;
        var (old, oldToken) = devices.Register("Antigo");
        string newToken;
        using (BlockWriting(first.Folder))
        {
            devices.Revoke(old.Id);
            (_, newToken) = devices.Register("Novo");
            devices.MarkSeen(devices.Devices[0].Id, route: null);

            Assert.Null(devices.Authenticate(oldToken));
            Assert.NotNull(devices.Authenticate(newToken));
            Assert.Single(first.Notifier.Messages, message => message.Contains("disco"));
        }
        first.Time.Advance(TimeSpan.FromSeconds(31));

        await using var second = new TestRuntime(first.Folder);
        Assert.Null(second.Runtime.Devices.Authenticate(oldToken));
        Assert.NotNull(second.Runtime.Devices.Authenticate(newToken));
    }

    [Fact]
    public async Task Celular_novo_nao_toma_o_lugar_de_quem_esta_conectado()
    {
        await using var test = new TestRuntime();
        var connected = "";
        using var store = new SecurityStore(
            Path.Combine(test.Folder, "lista.json"), new ReversingProtector(), test.Time, NullLogger<SecurityStore>.Instance);
        var devices = new DeviceRegistry(store, test.Runtime.Routes, test.Time, id => id == connected);
        List<string> revoked = [];
        devices.Revoked += revoked.Add;

        connected = devices.Register("Do dono").Device.Id; // conectado há tempo: é o visto por último há mais tempo
        test.Time.Advance(TimeSpan.FromMinutes(1));
        var forgotten = devices.Register("Esquecido").Device.Id;
        for (var i = 0; i < 19; i++)
        {
            test.Time.Advance(TimeSpan.FromMinutes(1));
            devices.Register($"Visita {i}");
        }
        Assert.Equal(20, devices.Devices.Count);
        Assert.Contains(devices.Devices, device => device.Id == connected);
        // Quem sai da lista perde o acesso como qualquer removido, em vez de continuar conectado sem aparecer.
        Assert.Equal([forgotten], revoked);
    }

    [Fact]
    public async Task Convite_para_usar_uma_rede_aparece_uma_vez_so_mesmo_reabrindo()
    {
        await using var first = new TestRuntime();
        var cafe = new LanNetwork("cafe", "Café");
        Assert.True(first.Runtime.Networks.ShouldAskAbout(cafe));
        Assert.False(first.Runtime.Networks.ShouldAskAbout(cafe));
        await using var second = new TestRuntime(first.Folder);
        Assert.False(second.Runtime.Networks.ShouldAskAbout(cafe));
        Assert.True(second.Runtime.Networks.ShouldAskAbout(new LanNetwork("trabalho", "Trabalho")));
    }

    /// <summary>Uma pasta no lugar do arquivo temporário faz toda gravação falhar, como em um disco cheio.</summary>
    private static Unblocker BlockWriting(string folder)
    {
        var obstacle = Path.Combine(folder, "security.json.tmp");
        Directory.CreateDirectory(obstacle);
        return new Unblocker(obstacle);
    }

    private sealed record Unblocker(string Folder) : IDisposable
    {
        public void Dispose() => Directory.Delete(Folder);
    }

    private static string WrongPin(string pin) => pin == "000000" ? "000001" : "000000";
}
