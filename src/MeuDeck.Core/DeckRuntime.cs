using MeuDeck.Core.Actions;
using MeuDeck.Core.Certificates;
using MeuDeck.Core.Config;
using MeuDeck.Core.Logging;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Security;
using MeuDeck.Core.Server;
using MeuDeck.Core.Spotify;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core;

/// <summary>O que o núcleo precisa receber do sistema em que está rodando.</summary>
public sealed record DeckRuntimeOptions
{
    public required string DataFolder { get; init; }

    public required ISecretProtector Protector { get; init; }

    public required IDesktopNotifier Notifier { get; init; }

    public required Func<ILoggerFactory, ISpotifyPlayer> CreateSpotifyPlayer { get; init; }

    /// <summary>Como falar com o OBS deste PC; ver <see cref="ObsSettings.Read"/>.</summary>
    public required Func<ObsSettings> ReadObsSettings { get; init; }

    /// <summary>De quanto em quanto tempo procurar o OBS enquanto ele não responde.</summary>
    public TimeSpan ObsRetryDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Endereços do PC e as redes em que eles estão; ver <see cref="LanDiscovery"/>.</summary>
    public required Func<IReadOnlyList<LanAddress>> DiscoverAddresses { get; init; }

    public string MachineName { get; init; } = Environment.MachineName;

    public TimeProvider Time { get; init; } = TimeProvider.System;

    public Action<ILoggingBuilder>? ConfigureLogging { get; init; }
}

/// <summary>Monta e liga as peças do MeuDeck. É o ponto de entrada do app da bandeja.</summary>
public sealed class DeckRuntime : IAsyncDisposable
{
    private readonly FileLoggerProvider _log;
    private readonly ILoggerFactory _loggers;

    public DeckRuntime(DeckRuntimeOptions options)
    {
        var folder = DataFolder = options.DataFolder;
        MachineName = options.MachineName;
        _log = new FileLoggerProvider(Path.Combine(folder, "logs"), options.Time);
        _loggers = LoggerFactory.Create(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Information).AddFilter("Microsoft", LogLevel.Warning).AddProvider(_log);
            options.ConfigureLogging?.Invoke(logging);
        });

        Config = new ConfigStore(Path.Combine(folder, "config.json"), _loggers.CreateLogger<ConfigStore>());
        var security = new SecurityStore(
            Path.Combine(folder, "security.json"), options.Protector, _loggers.CreateLogger<SecurityStore>());
        Devices = new DeviceRegistry(security, options.Time);
        Pairing = new PairingService(security, Devices, options.Time, _loggers.CreateLogger<PairingService>());

        Networks = new NetworkPermissions(security);
        Lan = new LanMonitor(options.DiscoverAddresses, Networks, _loggers.CreateLogger<LanMonitor>());
        Certificates = new CertificateManager(
            Path.Combine(folder, "certificates"), MachineName, options.Protector, options.Time,
            _loggers.CreateLogger<CertificateManager>());
        Spotify = options.CreateSpotifyPlayer(_loggers);
        ObsConfiguration = new ObsConfiguration(security, options.ReadObsSettings);
        Obs = new ObsStudio(ObsConfiguration.Read, options.ObsRetryDelay, _loggers.CreateLogger<ObsStudio>());
        ObsConfiguration.Changed += Obs.Reconnect;
        SceneButtons.Follow(Obs, Config, _loggers.CreateLogger(nameof(SceneButtons)));
        IReadOnlyList<IActionHandler> handlers =
        [
            new TestActionHandler(options.Notifier),
            new SpotifyActionHandler(Spotify),
            new ObsSceneActionHandler(Obs, _loggers.CreateLogger<ObsSceneActionHandler>()),
        ];
        Actions = new ActionDispatcher(Config, handlers, _loggers.CreateLogger<ActionDispatcher>());
        Live = new LiveState(Config, handlers, Spotify);
        Hub = new DeckHub(MachineName, Config, Live, Devices, Actions, options.Time, _loggers.CreateLogger<DeckHub>());

        var hosts = new HostPolicy(Lan);
        var endpoints = new PanelEndpoints(MachineName, new PanelFiles(), hosts, Pairing, Devices, Certificates, Spotify, Hub);
        Server = new DeckServer(
            security, Lan, Certificates, Hub, endpoints,
            new ConnectionGate(Lan, hosts, _loggers.CreateLogger<ConnectionGate>()), _loggers);

        Lan.Changed += () => Certificates.TryCover(Lan.Addresses.Select(address => address.Address));
        Config.Changed += _ => Hub.BroadcastLayout();
        Live.Changed += Hub.BroadcastLiveState;
        Devices.Revoked += Hub.Disconnect;
        Obs.Start(); // só depois de todos os interessados estarem ouvindo
    }

    public string DataFolder { get; }

    public string MachineName { get; }

    public ConfigStore Config { get; }

    public DeviceRegistry Devices { get; }

    public PairingService Pairing { get; }

    public NetworkPermissions Networks { get; }

    public LanMonitor Lan { get; }

    public CertificateManager Certificates { get; }

    public ISpotifyPlayer Spotify { get; }

    public ObsConfiguration ObsConfiguration { get; }

    public ObsStudio Obs { get; }

    public ActionDispatcher Actions { get; }

    public LiveState Live { get; }

    public DeckHub Hub { get; }

    public DeckServer Server { get; }

    public IReadOnlyList<string> RecentLogLines => _log.RecentLines;

    public ILogger CreateLogger<T>() => _loggers.CreateLogger<T>();

    /// <summary>Endereço que o celular deve abrir para um dos IPs do PC.</summary>
    public string UrlFor(LanAddress address) => $"https://{address.Address}:{Server.Port}";

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        await Obs.DisposeAsync();
        (Spotify as IDisposable)?.Dispose();
        Lan.Dispose();
        Certificates.Dispose();
        _loggers.Dispose();
        _log.Dispose(); // a fábrica não fecha registros criados fora dela
    }
}
