using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using MeuDeck.Core;
using MeuDeck.Core.Actions;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Config;
using MeuDeck.Core.Security;
using MeuDeck.Core.Images;
using MeuDeck.Core.Media;
using Microsoft.Extensions.Time.Testing;

namespace MeuDeck.Tests;

/// <summary>O que um teste muda no MeuDeck que vai abrir.</summary>
internal sealed record TestSetup
{
    /// <summary>Pasta de outro teste, para reabrir com os mesmos arquivos.</summary>
    public string? Folder { get; init; }

    /// <summary>
    /// Começa com o painel de uma instalação nova. Os outros testes usam um pequeno, para não mudarem a cada tecla
    /// pronta que o app ganhar.
    /// </summary>
    public bool HasDefaultPanel { get; init; }

    public IReadOnlyList<LanAddress> Addresses { get; init; } = [];

    public ISecretProtector Protector { get; init; } = new ReversingProtector();

    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;

    public TimeSpan PortPatience { get; init; }

    /// <summary>Versão que o programa diz ter. Sem ela, ele não procura atualizações.</summary>
    public string? AppVersion { get; init; }

    public HttpMessageHandler? Web { get; init; }
}

/// <summary>Um MeuDeck completo em pasta temporária, com servidor HTTPS de verdade.</summary>
internal sealed class TestRuntime : IAsyncDisposable
{
    private const string SmallPanel = """
        { "version": 5, "pages": [ { "id": "main", "name": "Principal", "buttons": [
          { "id": "spotify-previous", "name": "Anterior", "icon": "previous", "color": "#1db954", "action": { "type": "spotify", "command": "previous" } },
          { "id": "spotify-play-pause", "name": "Tocar", "icon": "play", "color": "#1db954", "action": { "type": "spotify", "command": "playPause" } },
          { "id": "spotify-next", "name": "Próxima", "icon": "next", "color": "#1db954", "action": { "type": "spotify", "command": "next" } },
          { "id": "test-connection", "name": "Testar conexão", "icon": "signal", "color": "#2f6bff", "action": { "type": "test" } } ] } ] }
        """;

    private readonly bool _ownsFolder;

    public TestRuntime(string? folder = null, params LanAddress[] addresses) : this(new TestSetup { Folder = folder, Addresses = addresses })
    {
    }

    public TestRuntime(TestSetup setup)
    {
        _ownsFolder = setup.Folder is null;
        Folder = setup.Folder ?? Directory.CreateTempSubdirectory("meudeck-teste-").FullName;
        if (_ownsFolder && !setup.HasDefaultPanel) File.WriteAllText(Path.Combine(Folder, "panel.json"), SmallPanel);
        Addresses = setup.Addresses;
        Time = new FakeTimeProvider(setup.Now);
        Runtime = new DeckRuntime(new DeckRuntimeOptions
        {
            DataFolder = Folder,
            MachineName = "PC-TESTE",
            Protector = setup.Protector,
            Notifier = Notifier,
            ReadObsSettings = () => ObsSettings,
            ObsRetryDelay = TimeSpan.FromMilliseconds(100),
            CreateDesktopApps = _ => Desktop,
            CreateMediaPlayer = _ => Media,
            WatchInterval = TimeSpan.FromMilliseconds(50),
            DiscoverAddresses = () => Addresses,
            PortPatience = setup.PortPatience,
            AppVersion = setup.AppVersion is null ? null : Version.Parse(setup.AppVersion),
            CreateWebHandler = () => setup.Web!,
            Time = Time,
        });
        Runtime.Networks.Allow(Home);
        // Antes de ligar o servidor, para os testes que só olham o certificado.
        Runtime.Certificates.TryPrepare();
    }

    /// <summary>Rede permitida em que os endereços dos testes ficam, salvo quando o teste diz outra.</summary>
    public static LanNetwork Home { get; } = new("casa", "Casa");

    public string Folder { get; }

    public IReadOnlyList<LanAddress> Addresses { get; set; }

    public FakeTimeProvider Time { get; }

    public RecordingNotifier Notifier { get; } = new();

    public FakeMedia Media { get; } = new();

    public FakeDesktop Desktop { get; } = new();

    public ObsSettings ObsSettings { get; set; } = new ObsSettings.NotFound();

    public DeckRuntime Runtime { get; }

    public Uri BaseAddress => new($"https://127.0.0.1:{Runtime.Server.Port}");

    public string Origin => BaseAddress.GetLeftPart(UriPartial.Authority);

    /// <summary>Confia somente na autoridade criada pelo MeuDeck, como um celular com ela instalada.</summary>
    public bool ValidateWithMeuDeckAuthority(X509Certificate? certificate)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(Runtime.Certificates.AuthorityFile));
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = Time.GetUtcNow().UtcDateTime;
        return chain.Build(new X509Certificate2(certificate!));
    }

    public HttpClient CreateBrowser(CookieContainer? cookies = null)
    {
        var handler = new SocketsHttpHandler
        {
            CookieContainer = cookies ?? new CookieContainer(),
            UseProxy = false,
            AllowAutoRedirect = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, _) => ValidateWithMeuDeckAuthority(certificate),
            },
        };
        var client = new HttpClient(handler) { BaseAddress = BaseAddress };
        client.DefaultRequestHeaders.Add("Origin", Origin);
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        await Runtime.DisposeAsync();
        if (_ownsFolder) Directory.Delete(Folder, recursive: true);
    }
}

internal sealed class RecordingNotifier : IDesktopNotifier
{
    public List<string> Messages { get; } = [];

    public void Notify(string title, string message)
    {
        lock (Messages) Messages.Add(message);
    }
}

/// <summary>Um player de mentira: anota o que recebeu, e o teste diz o que está tocando em cada modo.</summary>
internal sealed class FakeMedia : IMediaPlayer
{
    private readonly Dictionary<MediaMode, MediaState> _states = new()
    {
        [MediaMode.Spotify] = MediaState.Closed, [MediaMode.YouTube] = MediaState.Closed,
    };

    /// <summary>Um PNG não precisa estar completo para o servidor: só o começo é conferido.</summary>
    public static PanelImage Cover(byte variation = 0) =>
        PanelImage.TryCreate([0x89, (byte)'P', (byte)'N', (byte)'G', variation])!;

    public MediaMode Mode { get; set; }

    public MediaState State => _states[Mode];

    public string Details => "de mentira";

    public List<(MediaMode Mode, MediaCommand Command)> Commands { get; } = [];

    public List<int> Volumes { get; } = [];

    public int Openings { get; private set; }

    /// <summary>Quantas vezes alguém pediu para conferir o volume.</summary>
    public int Looks { get; private set; }

    public bool Accepts { get; set; } = true;

    public bool IsSpotifyInstalled { get; set; } = true;

    public event Action? StateChanged;

    public void Play(string title, string artist = "Artista", PanelImage? cover = null, MediaMode mode = MediaMode.Spotify) =>
        Change(new MediaState(true, true, true, true, title, artist, cover, Volume: 50), mode);

    public void Change(MediaState state, MediaMode mode = MediaMode.Spotify)
    {
        _states[mode] = state;
        StateChanged?.Invoke();
    }

    public Task<bool> SendAsync(MediaCommand command, CancellationToken cancellation)
    {
        Commands.Add((Mode, command));
        return Task.FromResult(Accepts);
    }

    public Task<bool> SetVolumeAsync(int volume, CancellationToken cancellation)
    {
        Volumes.Add(volume);
        if (Accepts) Change(State with { Volume = volume }, Mode);
        return Task.FromResult(Accepts);
    }

    public Task<bool> OpenSpotifyAsync(CancellationToken cancellation)
    {
        Openings++;
        return Task.FromResult(IsSpotifyInstalled);
    }

    public void Refresh() => Looks++;
}

/// <summary>Um Windows de mentira: anota o que foi aberto e deixa o teste dizer o que tem janela.</summary>
internal sealed class FakeDesktop : IDesktopApps
{
    private readonly ConcurrentDictionary<string, byte> _windows = new();

    /// <summary>Caminhos que o MeuDeck mandou abrir.</summary>
    public ConcurrentQueue<string> Opened { get; } = [];

    public AppOpening Result { get; set; } = AppOpening.Opened;

    /// <summary>Quantas vezes alguém perguntou o que está aberto.</summary>
    public int Looks { get; private set; }

    public bool Fails { get; set; }

    public Task<AppOpening> OpenAsync(AllowedApp app, CancellationToken cancellation)
    {
        Opened.Enqueue(app.Target);
        if (Result == AppOpening.Opened) _windows[app.Target] = 0;
        return Task.FromResult(Result);
    }

    public void Close(string target) => _windows.TryRemove(target, out _);

    public IReadOnlySet<string> FindOpen(IReadOnlyList<AllowedApp> apps)
    {
        Looks++;
        if (Fails) throw new InvalidOperationException("O sistema não respondeu.");
        return apps.Where(app => _windows.ContainsKey(app.Target)).Select(app => app.Id).ToHashSet();
    }
}

/// <summary>Troca a ordem dos bytes: basta para provar que o segredo não vai puro para o disco.</summary>
internal sealed class ReversingProtector : ISecretProtector
{
    public byte[] Protect(byte[] data) => [.. data.Reverse()];

    public byte[] Unprotect(byte[] data) => [.. data.Reverse()];
}
