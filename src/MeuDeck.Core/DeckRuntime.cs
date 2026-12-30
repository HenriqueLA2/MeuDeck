using MeuDeck.Core.Actions;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Certificates;
using MeuDeck.Core.Config;
using MeuDeck.Core.Editing;
using MeuDeck.Core.Images;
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

    public required Func<ILoggerFactory, IDesktopApps> CreateDesktopApps { get; init; }

    /// <summary>De quanto em quanto tempo ver quais aplicativos estão abertos.</summary>
    public TimeSpan OpenAppsInterval { get; init; } = TimeSpan.FromSeconds(2);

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
    private readonly OpenApps _openApps;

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
        _ = new SceneButtons(Obs, Config, _loggers.CreateLogger<SceneButtons>());
        Apps = new AllowedApps(folder, _loggers.CreateLogger<AllowedApps>());
        var desktop = options.CreateDesktopApps(_loggers);
        _openApps = new OpenApps(
            Apps, desktop, () => Hub!.Phones.Count > 0, options.OpenAppsInterval, _loggers.CreateLogger<OpenApps>());
        IReadOnlyList<IActionHandler> handlers =
        [
            // Também é a ordem em que o celular vê as ações ao montar uma tecla.
            new SpotifyActionHandler(Spotify),
            new ObsSceneActionHandler(Obs, _loggers.CreateLogger<ObsSceneActionHandler>()),
            new AppActionHandler(Apps, desktop, _openApps),
            new TestActionHandler(options.Notifier),
        ];
        Actions = new ActionDispatcher(Config, handlers, _loggers.CreateLogger<ActionDispatcher>());
        Live = new LiveState(Config, handlers, Spotify);
        Editor = new DeckEditor(Config, new ActionCatalog(handlers), _loggers.CreateLogger<DeckEditor>());
        Hub = new DeckHub(MachineName, Config, Live, Devices, Actions, Editor, options.Time, _loggers.CreateLogger<DeckHub>());

        var hosts = new HostPolicy(Lan);
        var endpoints = new PanelEndpoints(MachineName, new PanelFiles(), hosts, Pairing, Devices, Certificates, FindImage, Hub);
        Server = new DeckServer(
            security, Lan, Certificates, Hub, endpoints,
            new ConnectionGate(Lan, hosts, _loggers.CreateLogger<ConnectionGate>()), _loggers);

        Lan.Changed += () => Certificates.TryCover(Lan.Addresses.Select(address => address.Address));
        Config.Changed += _ => Hub.BroadcastLayout();
        Live.Changed += Hub.BroadcastLiveState;
        Devices.Revoked += Hub.Disconnect;
        Apps.Changed += change =>
        {
            Config.Update(config => AppButtons.Apply(config, change));
            Task.Run(_openApps.Refresh);
        };
        Hub.PhonesChanged += () => Task.Run(_openApps.Refresh); // quem acabou de conectar já vê a situação atual
        // Só depois de todos os interessados estarem ouvindo.
        Obs.Start();
        _openApps.Start();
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

    /// <summary>Aplicativos que o celular pode abrir.</summary>
    public AllowedApps Apps { get; }

    public ObsConfiguration ObsConfiguration { get; }

    public ObsStudio Obs { get; }

    public ActionDispatcher Actions { get; }

    public LiveState Live { get; }

    /// <summary>Muda as páginas e os botões a pedido do celular.</summary>
    public DeckEditor Editor { get; }

    public DeckHub Hub { get; }

    public DeckServer Server { get; }

    public IReadOnlyList<string> RecentLogLines => _log.RecentLines;

    public ILogger CreateLogger<T>() => _loggers.CreateLogger<T>();

    /// <summary>Endereço que o celular deve abrir para um dos IPs do PC.</summary>
    public string UrlFor(LanAddress address) => $"https://{address.Address}:{Server.Port}";

    private PanelImage? FindImage(string id) =>
        Spotify.State.Cover is { } cover && cover.Id == id ? cover : Apps.FindIcon(id);

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        await Obs.DisposeAsync();
        await _openApps.DisposeAsync();
        (Spotify as IDisposable)?.Dispose();
        Lan.Dispose();
        Certificates.Dispose();
        _loggers.Dispose();
        _log.Dispose(); // a fábrica não fecha registros criados fora dela
    }
}
