using MeuDeck.App.Platform;
using MeuDeck.Core;
using MeuDeck.Core.Network;
using MeuDeck.Core.Server;
using Microsoft.Extensions.Logging;
using Windows.Networking.Connectivity;

namespace MeuDeck.App;

/// <summary>O que falta, se falta, para o celular conseguir conectar.</summary>
internal enum Readiness
{
    Starting,
    Failed,
    NoNetwork,
    UnknownNetwork,
    NeedsNetworkPermission,
    NeedsFirewall,
    FirewallBlocksEverything,
    Ready,
}

/// <summary>
/// Junta servidor, firewall e redes. O servidor só abre para fora do PC em uma rede permitida e com o
/// firewall liberado; quando algo muda, a decisão é refeita.
/// </summary>
internal sealed class DeckController : IAsyncDisposable
{
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _deciding = new(1, 1);
    private FirewallReport _firewall = new(null, false, "ainda não conferido");
    private bool _started;
    private string? _unexpectedProblem;

    public DeckController(DeckRuntime runtime)
    {
        Runtime = runtime;
        _logger = runtime.CreateLogger<DeckController>();
        runtime.Lan.Changed += () => _ = ApplyAsync();
        runtime.Networks.Changed += () => _ = ApplyAsync();
        runtime.Pairing.Changed += () => Changed?.Invoke();
        runtime.Devices.Changed += () => Changed?.Invoke();
        runtime.Hub.PhonesChanged += () => Changed?.Invoke();
        runtime.Obs.StateChanged += () => Changed?.Invoke();
        runtime.Apps.Changed += _ => Changed?.Invoke();
        // Depois de receber um IP, o Windows ainda leva alguns segundos para reconhecer a rede. Sem este
        // aviso, resta a releitura que a janela faz enquanto espera.
        if (!WinApi.Try(() => NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged))
            _logger.LogWarning("O Windows não vai avisar sobre mudanças de rede.");
    }

    public DeckRuntime Runtime { get; }

    public string? Problem => _unexpectedProblem ?? Runtime.Server.Problem;

    public string FirewallDetails => _firewall.Details;

    /// <summary>A rede que o botão "Permitir nesta rede" vai permitir.</summary>
    public LanNetwork? NetworkToAllow => Runtime.Lan.Addresses.Select(address => address.Network).FirstOrDefault(network => network is not null);

    public Readiness Readiness =>
        !_started ? Readiness.Starting
        : Problem is not null ? Readiness.Failed
        : Runtime.Lan.Addresses.Count == 0 ? Readiness.NoNetwork
        : NetworkToAllow is null ? Readiness.UnknownNetwork
        : Runtime.Lan.AllowedAddresses.Count == 0 ? Readiness.NeedsNetworkPermission
        : _firewall.IsAllowed == false ? Readiness.NeedsFirewall
        : _firewall.BlocksEverything ? Readiness.FirewallBlocksEverything
        : Readiness.Ready;

    public event Action? Changed;

    /// <summary>Liga o servidor ou ajusta quem pode alcançá-lo. Nunca depende da thread da janela.</summary>
    public Task ApplyAsync() => Task.Run(ApplySafelyAsync);

    /// <summary>Permite a rede atual, se faltar, e pede ao Windows a liberação no firewall, se faltar.</summary>
    public async Task AllowAsync()
    {
        if (Runtime.Lan.AllowedAddresses.Count == 0 && NetworkToAllow is { } network)
        {
            _logger.LogInformation("Rede permitida: {Rede}.", network.Name);
            Runtime.Networks.Allow(network);
        }
        var port = Runtime.Server.Port;
        if (await Task.Run(() => Firewall.Check(port).IsAllowed == false))
        {
            var allowed = await Task.Run(() => Firewall.RequestPermission(port));
            _logger.LogInformation("Pedido de liberação no firewall: {Resultado}.", allowed ? "aceito" : "recusado ou sem sucesso");
        }
        await ApplyAsync();
    }

    public async ValueTask DisposeAsync()
    {
        WinApi.Try(() => NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged);
        await Runtime.DisposeAsync();
    }

    private void OnNetworkStatusChanged(object sender) => Runtime.Lan.RefreshSoon();

    private async Task ApplySafelyAsync()
    {
        await _deciding.WaitAsync();
        try
        {
            await DecideAsync();
            _unexpectedProblem = null;
        }
        catch (Exception ex)
        {
            // Ninguém acima espera por esta tarefa: sem isto, a janela ficaria em "Iniciando" para sempre.
            _logger.LogError(ex, "Falha ao ligar o servidor.");
            _unexpectedProblem = $"O servidor não ligou: {ex.Message}";
        }
        finally
        {
            _deciding.Release();
        }
        _started = true;
        Changed?.Invoke();
    }

    /// <summary>
    /// O servidor começa só para este PC. Abrir para a rede antes de a regra existir faria o Windows
    /// mostrar o próprio aviso, que cria uma regra ampla demais ou um bloqueio.
    /// </summary>
    private async Task DecideAsync()
    {
        var server = Runtime.Server;
        if (server.Status is ServerStatus.Stopped or ServerStatus.Failed) await server.StartAsync(exposeToLan: false);
        while (server.Status != ServerStatus.Failed)
        {
            var port = server.Port;
            _firewall = Firewall.Check(port);
            var expose = Runtime.Lan.AllowedAddresses.Count > 0 && _firewall.IsAllowed != false;
            if (expose != (server.Status == ServerStatus.Running))
            {
                _logger.LogInformation(
                    "Servidor {Alcance}; firewall: {Situacao}.", expose ? "aberto para a rede" : "só neste PC", FirewallDetails);
                await server.StartAsync(expose);
            }
            // Se a porta mudou ao abrir para a rede, a regra precisa ser conferida de novo.
            if (server.Port == port) return;
        }
    }
}
