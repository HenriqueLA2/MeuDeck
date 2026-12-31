using System.Net;
using System.Net.Sockets;
using MeuDeck.Core.Certificates;
using MeuDeck.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Server;

public enum ServerStatus
{
    Stopped,
    /// <summary>Só este PC alcança o servidor: falta permitir a rede ou liberar no firewall.</summary>
    LocalOnly,
    Running,
    Failed,
}

/// <summary>Liga e desliga o servidor HTTPS embutido.</summary>
public sealed class DeckServer : IAsyncDisposable
{
    private const int PortAttempts = 10;
    private static readonly TimeSpan PortRetry = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan GoodbyeTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ShutdownTime = TimeSpan.FromSeconds(2);

    private readonly SecurityStore _security;
    private readonly CertificateManager _certificates;
    private readonly DeckHub _hub;
    private readonly PanelEndpoints _endpoints;
    private readonly ConnectionGate _gate;
    private readonly TimeSpan _portPatience;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private WebApplication? _app;

    /// <param name="portPatience">Quanto esperar pela porta de sempre antes de mudar para outra.</param>
    internal DeckServer(
        SecurityStore security, CertificateManager certificates, DeckHub hub, PanelEndpoints endpoints, ConnectionGate gate,
        TimeSpan portPatience, ILoggerFactory loggers)
    {
        (_security, _certificates, _portPatience) = (security, certificates, portPatience);
        (_hub, _endpoints, _gate, _loggers) = (hub, endpoints, gate, loggers);
        _logger = loggers.CreateLogger<DeckServer>();
        Port = security.Port;
    }

    public ServerStatus Status { get; private set; } = ServerStatus.Stopped;

    public int Port { get; private set; }

    /// <summary>Por que o servidor não ligou, quando <see cref="Status"/> é Failed.</summary>
    public string? Problem { get; private set; }

    public event Action? Changed;

    /// <param name="exposeToLan">
    /// Falso fora das redes permitidas ou sem o firewall liberado: o servidor atende só ao próprio PC.
    /// </param>
    public async Task StartAsync(bool exposeToLan)
    {
        await _lifecycle.WaitAsync();
        try
        {
            await StopCoreAsync();
            _hub.Reopen();
            Problem = null;
            if (_certificates.TryPrepare())
                _app = await StartOnFreePortAsync(exposeToLan ? IPAddress.Any : IPAddress.Loopback);
            else
                Problem = "O sistema não permitiu criar o certificado do painel.";
            Status = _app is null ? ServerStatus.Failed : exposeToLan ? ServerStatus.Running : ServerStatus.LocalOnly;
        }
        finally
        {
            _lifecycle.Release();
        }
        Changed?.Invoke();
    }

    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync();
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            _lifecycle.Release();
        }
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _lifecycle.Dispose();
    }

    /// <summary>
    /// A porta está no link de cada celular, então trocá-la obriga todos a ler o QR code de novo. Por isso espera um
    /// pouco pela de sempre: quem a ocupa costuma ser algo passageiro, como a versão anterior terminando de fechar.
    /// </summary>
    private async Task<WebApplication?> StartOnFreePortAsync(IPAddress address)
    {
        var first = _security.Port;
        for (var port = first; port < first + PortAttempts; port++)
        {
            if (await TryStartAsync(address, port, port == first ? _portPatience : TimeSpan.Zero) is not { } app) continue;
            Port = port;
            if (port != first) _security.SetPort(port);
            _logger.LogInformation("Servidor ligado em {Endereco}:{Porta}.", address, port);
            return app;
        }
        Problem = $"Nenhuma porta livre entre {first} e {first + PortAttempts - 1}.";
        _logger.LogError("{Problema}", Problem);
        return null;
    }

    private async Task<WebApplication?> TryStartAsync(IPAddress address, int port, TimeSpan patience)
    {
        var deadline = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        while (true)
        {
            var app = Build(address, port);
            try
            {
                await app.StartAsync();
                return app;
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                await app.DisposeAsync();
                if (Environment.TickCount64 < deadline)
                {
                    await Task.Delay(PortRetry);
                    continue;
                }
                _logger.LogWarning("A porta {Porta} está ocupada: {Motivo}", port, ex.Message);
                return null;
            }
        }
    }

    private WebApplication Build(IPAddress address, int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        // Sem appsettings.json nem variáveis de ambiente: nada externo muda como o servidor se expõe.
        builder.Configuration.Sources.Clear();
        builder.Services.AddSingleton(_loggers);
        builder.Services.AddSingleton<IHostLifetime, EmbeddedLifetime>();
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = ShutdownTime);
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = 64 * 1024;
            options.Limits.MaxConcurrentConnections = 100;
            options.Limits.MaxConcurrentUpgradedConnections = 30;
            options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
            // O padrão, de mais de dois minutos, deixaria conexões caladas ocuparem o lugar de um celular.
            options.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
            options.Listen(address, port, listen =>
            {
                listen.Protocols = HttpProtocols.Http1;
                listen.Use(next => connection => _gate.HandleAsync(connection, next));
                listen.UseHttps(https => https.ServerCertificateSelector = (connection, _) =>
                    _certificates.For((connection?.LocalEndPoint as IPEndPoint)?.Address));
            });
        });

        var app = builder.Build();
        _endpoints.Map(app);
        return app;
    }

    private async Task StopCoreAsync()
    {
        if (_app is null) return;
        await _hub.CloseAllAsync(GoodbyeTime);
        await _app.StopAsync(ShutdownTime);
        await _app.DisposeAsync();
        _app = null;
        Status = ServerStatus.Stopped;
        _logger.LogInformation("Servidor desligado.");
    }

    /// <summary>O servidor vive dentro do app de bandeja, então não deve reagir a Ctrl+C.</summary>
    private sealed class EmbeddedLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
