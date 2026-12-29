using MeuDeck.App.Platform;
using MeuDeck.Core;
using MeuDeck.Core.Server;
using Microsoft.Extensions.Logging;

namespace MeuDeck.App;

/// <summary>O que falta, se falta, para o celular conseguir conectar.</summary>
internal enum Readiness
{
    Starting,
    NeedsFirewall,
    PublicNetwork,
    NoNetwork,
    Failed,
    Ready,
}

/// <summary>Junta servidor, firewall e rede e resume a situação para a janela.</summary>
internal sealed class DeckController : IAsyncDisposable
{
    private readonly ILogger _logger;
    private FirewallReport _firewall = new(null, false, "ainda não conferido");
    private bool _started;
    private string? _unexpectedProblem;

    public DeckController(DeckRuntime runtime)
    {
        Runtime = runtime;
        _logger = runtime.CreateLogger<DeckController>();
        runtime.Lan.Changed += () => Changed?.Invoke();
        runtime.Pairing.Changed += () => Changed?.Invoke();
        runtime.Devices.Changed += () => Changed?.Invoke();
        runtime.Hub.PhonesChanged += () => Changed?.Invoke();
    }

    public DeckRuntime Runtime { get; }

    public string? Problem => _unexpectedProblem ?? Runtime.Server.Problem;

    public string FirewallDetails => _firewall.Details + (_firewall.IsPublicNetwork ? "; rede marcada como pública" : "");

    public Readiness Readiness =>
        !_started ? Readiness.Starting
        : Problem is not null ? Readiness.Failed
        : _firewall.IsAllowed == false ? Readiness.NeedsFirewall
        : Runtime.Lan.Addresses.Count == 0 ? Readiness.NoNetwork
        : _firewall.IsPublicNetwork ? Readiness.PublicNetwork
        : Readiness.Ready;

    public event Action? Changed;

    /// <summary>
    /// Liga o servidor primeiro só para este PC e o abre para a rede apenas com o firewall liberado.
    /// Assim o Windows não mostra o próprio aviso, que cria uma regra ampla demais ou um bloqueio.
    /// </summary>
    public Task StartAsync() => Task.Run(StartSafelyAsync); // nunca depende da thread da janela

    private async Task StartSafelyAsync()
    {
        try
        {
            await StartServerAsync();
            _unexpectedProblem = null;
        }
        catch (Exception ex)
        {
            // Ninguém acima espera por esta tarefa: sem isto, a janela ficaria em "Iniciando" para sempre.
            _logger.LogError(ex, "Falha ao ligar o servidor.");
            _unexpectedProblem = $"O servidor não ligou: {ex.Message}";
        }
        _started = true;
        Changed?.Invoke();
    }

    private async Task StartServerAsync()
    {
        await Runtime.Server.StartAsync(exposeToLan: false);
        while (Runtime.Server.Status != ServerStatus.Failed)
        {
            var port = Runtime.Server.Port;
            _firewall = Firewall.Check(port);
            _logger.LogInformation("Firewall na porta {Porta}: {Situacao}.", port, FirewallDetails);

            var expose = _firewall.IsAllowed != false;
            if (expose || Runtime.Server.Status == ServerStatus.Running) await Runtime.Server.StartAsync(expose);
            // Se a porta mudou ao abrir para a rede, a regra precisa ser conferida de novo.
            if (Runtime.Server.Port == port) return;
        }
    }

    /// <summary>Pede ao Windows para liberar o firewall e, se der certo, abre o servidor para a rede.</summary>
    public async Task<bool> AllowFirewallAsync()
    {
        var allowed = await Task.Run(() => Firewall.RequestPermission(Runtime.Server.Port));
        _logger.LogInformation("Pedido de liberação no firewall: {Resultado}.", allowed ? "aceito" : "recusado ou sem sucesso");
        if (allowed) await StartAsync();
        return allowed;
    }

    /// <summary>Percebe quando a pessoa muda a rede de pública para privada nas configurações.</summary>
    public async Task RefreshNetworkProfileAsync()
    {
        if (await Task.Run(Firewall.IsOnPublicNetwork) is not { } isPublic || isPublic == _firewall.IsPublicNetwork) return;
        _firewall = _firewall with { IsPublicNetwork = isPublic };
        Changed?.Invoke();
    }

    public ValueTask DisposeAsync() => Runtime.DisposeAsync();
}
