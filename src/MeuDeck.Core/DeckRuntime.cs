using MeuDeck.Core.Actions;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Certificates;
using MeuDeck.Core.Config;
using MeuDeck.Core.Copies;
using MeuDeck.Core.Editing;
using MeuDeck.Core.Images;
using MeuDeck.Core.Logging;
using MeuDeck.Core.Media;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Security;
using MeuDeck.Core.Server;
using MeuDeck.Core.Updates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MeuDeck.Core;

/// <summary>O que o núcleo precisa receber do sistema em que está rodando.</summary>
public sealed record DeckRuntimeOptions
{
    public required string DataFolder { get; init; }

    public required ISecretProtector Protector { get; init; }

    public required IDesktopNotifier Notifier { get; init; }

    public required Func<ILoggerFactory, IDesktopApps> CreateDesktopApps { get; init; }

    /// <summary>Chamado depois de <see cref="CreateDesktopApps"/>.</summary>
    public required Func<ILoggerFactory, IMediaPlayer> CreateMediaPlayer { get; init; }

    /// <summary>Como falar com o OBS deste PC; ver <see cref="ObsSettings.Read"/>.</summary>
    public required Func<ObsSettings> ReadObsSettings { get; init; }

    /// <summary>De quanto em quanto tempo procurar o OBS enquanto ele não responde.</summary>
    public TimeSpan ObsRetryDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Quanto esperar pela porta de sempre antes de mudar para outra, o que obriga a ler o QR code de novo.</summary>
    public TimeSpan PortPatience { get; init; } = TimeSpan.FromSeconds(6);

    /// <summary>De quanto em quanto tempo conferir as janelas abertas e o volume, com um celular conectado.</summary>
    public TimeSpan WatchInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Endereços do PC e as redes em que eles estão; ver <see cref="LanDiscovery"/>.</summary>
    public required Func<IReadOnlyList<LanAddress>> DiscoverAddresses { get; init; }

    /// <summary>Versão deste programa, para saber se saiu uma mais nova. Nula, ele não procura.</summary>
    public Version? AppVersion { get; init; }

    /// <summary>Por onde sair para a internet, o que só acontece para procurar uma versão nova.</summary>
    public Func<HttpMessageHandler> CreateWebHandler { get; init; } = UpdateChecker.CreateHandler;

    public string MachineName { get; init; } = Environment.MachineName;

    public TimeProvider Time { get; init; } = TimeProvider.System;

    public Action<ILoggingBuilder>? ConfigureLogging { get; init; }
}

/// <summary>Monta e liga as peças do MeuDeck. É o ponto de entrada do app da bandeja.</summary>
public sealed class DeckRuntime : IAsyncDisposable
{
    private const string DiskProblem = "O disco do PC pode estar cheio. Libere espaço, e o MeuDeck guarda sozinho o que falta.";

    private readonly FileLoggerProvider _log;
    private readonly ILoggerFactory _loggers;
    private readonly SecurityStore _security;
    private readonly IMediaPlayer _player;
    private readonly PanelWatch _watch;

    /// <exception cref="DataFileException">Um arquivo não pode ser usado agora. A mensagem é para a pessoa.</exception>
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

        try
        {
            Config = new ConfigStore(PanelPath(folder), Path.Combine(folder, "config.json"), _loggers.CreateLogger<ConfigStore>());
            _security = new SecurityStore(SecurityPath(folder), options.Protector, options.Time, _loggers.CreateLogger<SecurityStore>());
            Apps = new AllowedApps(folder, _loggers.CreateLogger<AllowedApps>());
            if (options.AppVersion is { } version)
            {
                Updates = new UpdateChecker(
                    Path.Combine(folder, "updates.json"), version, options.CreateWebHandler(), options.Time,
                    _loggers.CreateLogger<UpdateChecker>());
            }
        }
        catch (DataFileException)
        {
            _security?.Dispose();
            _loggers.Dispose();
            _log.Dispose();
            throw;
        }
        Crashes = new CrashLog(folder);
        Photo = new ThemePhoto(folder, _loggers.CreateLogger<ThemePhoto>());
        Copies = new PanelCopies(Path.Combine(folder, "copies"), Config, Apps, Photo, options.Time, _loggers.CreateLogger<PanelCopies>());
        OpeningProblems =
        [
            .. new[] { Config.Loss, _security.Loss, Apps.Loss, _security.IsSaved ? null : DiskProblem }.OfType<string>(),
        ];
        Networks = new NetworkPermissions(_security);
        Lan = new LanMonitor(options.DiscoverAddresses, Networks, _loggers.CreateLogger<LanMonitor>());
        Routes = new PhoneRoutes(Lan, _security);
        Devices = new DeviceRegistry(_security, Routes, options.Time, id => Hub!.IsConnected(id));
        Pairing = new PairingService(_security, Devices, options.Time, _loggers.CreateLogger<PairingService>());
        Certificates = new CertificateManager(
            Path.Combine(folder, "certificates"), MachineName, options.Protector, options.Time,
            _loggers.CreateLogger<CertificateManager>());
        ObsConfiguration = new ObsConfiguration(_security, options.ReadObsSettings);
        Obs = new ObsStudio(ObsConfiguration.Read, options.ObsRetryDelay, _loggers.CreateLogger<ObsStudio>());
        ObsConfiguration.Changed += Obs.Reconnect;
        _ = new SceneButtons(Obs, Config, _loggers.CreateLogger<SceneButtons>());
        var desktop = options.CreateDesktopApps(_loggers);
        var openApps = new OpenApps(Apps, desktop, _loggers.CreateLogger<OpenApps>());
        _player = options.CreateMediaPlayer(_loggers);
        Media = new MediaRemote(Path.Combine(folder, "media.json"), _player, _loggers.CreateLogger<MediaRemote>());
        _watch = new PanelWatch(() => Hub!.Phones.Count > 0, options.WatchInterval, () =>
        {
            openApps.Refresh();
            Media.Refresh();
        }, _loggers.CreateLogger<PanelWatch>());
        IReadOnlyList<IActionHandler> handlers =
        [
            // Também é a ordem em que o celular vê as ações ao montar uma tecla.
            new MediaActionHandler(Media),
            new ObsSceneActionHandler(Obs, _loggers.CreateLogger<ObsSceneActionHandler>()),
            new ObsControlActionHandler(Obs, _loggers.CreateLogger<ObsControlActionHandler>()),
            new AppActionHandler(Apps, desktop, openApps),
            new TestActionHandler(options.Notifier),
        ];
        Actions = new ActionDispatcher(Config, handlers, _loggers.CreateLogger<ActionDispatcher>());
        Live = new LiveState(Config, handlers, Media, Obs, openApps);
        Editor = new DeckEditor(Config, new ActionCatalog(handlers), Photo, _loggers.CreateLogger<DeckEditor>());
        Hub = new DeckHub(MachineName, Config, Live, Devices, Actions, Editor, options.Time, _loggers.CreateLogger<DeckHub>());

        var hosts = new HostPolicy(Lan);
        var endpoints = new PanelEndpoints(
            MachineName, new PanelFiles(), hosts, Pairing, Devices, Routes, Certificates, FindImage, Photo, Hub);
        Server = new DeckServer(
            _security, Certificates, Hub, endpoints,
            new ConnectionGate(Lan, hosts, _loggers.CreateLogger<ConnectionGate>()), options.PortPatience, _loggers);

        _security.SaveFailed += () => options.Notifier.Notify("O MeuDeck não conseguiu gravar", DiskProblem);
        Config.Changed += _ => Hub.BroadcastLayout();
        Live.Changed += Hub.BroadcastLiveState;
        Devices.Revoked += Hub.Disconnect;
        var appButtons = new AppButtons();
        Apps.Changed += change =>
        {
            Config.Update(config => appButtons.Apply(config, change));
            _watch.CheckNow();
        };
        Hub.PhonesChanged += _watch.CheckNow; // quem acabou de conectar já vê a situação atual
        // Só depois de todos os interessados estarem ouvindo.
        Obs.Start();
        _watch.Start();
    }

    /// <summary>
    /// Confere se esta versão pode usar os dados da pasta, sem abrir nada. Serve para decidir antes de fechar o
    /// MeuDeck que já está aberto: se este programa é antigo demais, é o outro que deve continuar.
    /// </summary>
    /// <exception cref="DataFileException">Não pode. A mensagem é para a pessoa.</exception>
    public static void CheckData(string folder)
    {
        new JsonFile<DeckConfig>(PanelPath(folder), DeckConfig.CurrentVersion, NullLogger.Instance).RefuseNewer();
        SecurityStore.CheckData(SecurityPath(folder));
    }

    public string DataFolder { get; }

    public string MachineName { get; }

    /// <summary>O que deu errado ao abrir os arquivos, em frases para a pessoa. Quase sempre vazio.</summary>
    public IReadOnlyList<string> OpeningProblems { get; }

    public ConfigStore Config { get; }

    /// <summary>Procura versões novas; nulo se o programa não disse qual é a dele.</summary>
    public UpdateChecker? Updates { get; }

    /// <summary>Cópias de segurança do painel.</summary>
    public PanelCopies Copies { get; }

    /// <summary>A foto de fundo do tema Personalizado.</summary>
    public ThemePhoto Photo { get; }

    public DeviceRegistry Devices { get; }

    public PairingService Pairing { get; }

    public NetworkPermissions Networks { get; }

    public LanMonitor Lan { get; }

    /// <summary>Por qual endereço do PC cada celular chega.</summary>
    public PhoneRoutes Routes { get; }

    public CertificateManager Certificates { get; }

    /// <summary>O que as teclas de música e vídeo controlam.</summary>
    public MediaRemote Media { get; }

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

    public CrashLog Crashes { get; }

    public ILogger CreateLogger<T>() => _loggers.CreateLogger<T>();

    /// <summary>Volta ao painel de uma cópia e confere de novo as cenas do OBS, que podem ter mudado desde então.</summary>
    /// <exception cref="IOException">O disco não aceitou.</exception>
    public void Restore(PanelCopy copy)
    {
        Copies.Restore(copy);
        Obs.Reconnect();
    }

    /// <summary>Endereço que o celular deve abrir para um dos IPs do PC.</summary>
    public string UrlFor(LanAddress address) => $"https://{address.Address}:{Server.Port}";

    private static string PanelPath(string folder) => Path.Combine(folder, "panel.json");

    private static string SecurityPath(string folder) => Path.Combine(folder, "security.json");

    private PanelImage? FindImage(string id) =>
        Media.State.Cover is { } cover && cover.Id == id ? cover : Apps.FindIcon(id) ?? Photo.Find(id);

    public async ValueTask DisposeAsync()
    {
        Updates?.Dispose();
        await Server.DisposeAsync();
        await Obs.DisposeAsync();
        await _watch.DisposeAsync();
        (_player as IDisposable)?.Dispose();
        Lan.Dispose();
        Certificates.Dispose();
        _security.Dispose();
        _loggers.Dispose();
        _log.Dispose(); // a fábrica não fecha registros criados fora dela
    }
}
