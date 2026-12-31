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
using MeuDeck.Core.Spotify;
using Microsoft.Extensions.Time.Testing;

namespace MeuDeck.Tests;

/// <summary>O que um teste muda no MeuDeck que vai abrir.</summary>
internal sealed record TestSetup
{
    /// <summary>Pasta de outro teste, para reabrir com os mesmos arquivos.</summary>
    public string? Folder { get; init; }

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
    private readonly bool _ownsFolder;

    public TestRuntime(string? folder = null, params LanAddress[] addresses) : this(new TestSetup { Folder = folder, Addresses = addresses })
    {
    }

    public TestRuntime(TestSetup setup)
    {
        _ownsFolder = setup.Folder is null;
        Folder = setup.Folder ?? Directory.CreateTempSubdirectory("meudeck-teste-").FullName;
        Addresses = setup.Addresses;
        Time = new FakeTimeProvider(setup.Now);
        Runtime = new DeckRuntime(new DeckRuntimeOptions
        {
            DataFolder = Folder,
            MachineName = "PC-TESTE",
            Protector = setup.Protector,
            Notifier = Notifier,
            CreateSpotifyPlayer = _ => Spotify,
            ReadObsSettings = () => ObsSettings,
            ObsRetryDelay = TimeSpan.FromMilliseconds(100),
            CreateDesktopApps = _ => Desktop,
            OpenAppsInterval = TimeSpan.FromMilliseconds(50),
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

    public FakeSpotify Spotify { get; } = new();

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

internal sealed class FakeSpotify : ISpotifyPlayer
{
    /// <summary>Um PNG não precisa estar completo para o servidor: só o começo é conferido.</summary>
    public static PanelImage Cover(byte variation = 0) =>
        PanelImage.TryCreate([0x89, (byte)'P', (byte)'N', (byte)'G', variation])!;

    public SpotifyState State { get; private set; } = SpotifyState.Closed;

    public string Details => "de mentira";

    public List<SpotifyCommand> Commands { get; } = [];

    public bool Accepts { get; set; } = true;

    public event Action? StateChanged;

    public void Play(string title, string artist = "Artista", PanelImage? cover = null) =>
        Change(new SpotifyState(true, true, true, true, title, artist, cover));

    public void Change(SpotifyState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public Task<bool> SendAsync(SpotifyCommand command, CancellationToken cancellation)
    {
        Commands.Add(command);
        return Task.FromResult(Accepts);
    }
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
