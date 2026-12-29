using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using MeuDeck.Core;
using MeuDeck.Core.Actions;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Config;
using MeuDeck.Core.Security;
using MeuDeck.Core.Spotify;
using Microsoft.Extensions.Time.Testing;

namespace MeuDeck.Tests;

/// <summary>Um MeuDeck completo em pasta temporária, com servidor HTTPS de verdade.</summary>
internal sealed class TestRuntime : IAsyncDisposable
{
    private readonly bool _ownsFolder;

    public TestRuntime(string? folder = null, params LanAddress[] addresses) : this(new ReversingProtector(), folder, addresses)
    {
    }

    public TestRuntime(ISecretProtector protector, string? folder = null, params LanAddress[] addresses)
    {
        _ownsFolder = folder is null;
        Folder = folder ?? Directory.CreateTempSubdirectory("meudeck-teste-").FullName;
        Addresses = addresses;
        Runtime = new DeckRuntime(new DeckRuntimeOptions
        {
            DataFolder = Folder,
            MachineName = "PC-TESTE",
            Protector = protector,
            Notifier = Notifier,
            CreateSpotifyPlayer = _ => Spotify,
            ReadObsSettings = () => ObsSettings,
            ObsRetryDelay = TimeSpan.FromMilliseconds(100),
            DiscoverAddresses = () => Addresses,
            Time = Time,
        });
        Runtime.Networks.Allow(Home);
        // Antes de ligar o servidor, para os testes que só olham o certificado.
        Runtime.Certificates.TryCover(addresses.Select(address => address.Address));
    }

    /// <summary>Rede permitida em que os endereços dos testes ficam, salvo quando o teste diz outra.</summary>
    public static LanNetwork Home { get; } = new("casa", "Casa");

    public string Folder { get; }

    public IReadOnlyList<LanAddress> Addresses { get; set; }

    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    public RecordingNotifier Notifier { get; } = new();

    public FakeSpotify Spotify { get; } = new();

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
    public static CoverImage Cover(byte variation = 0) =>
        CoverImage.TryCreate([0x89, (byte)'P', (byte)'N', (byte)'G', variation])!;

    public SpotifyState State { get; private set; } = SpotifyState.Closed;

    public string Details => "de mentira";

    public List<SpotifyCommand> Commands { get; } = [];

    public bool Accepts { get; set; } = true;

    public event Action? StateChanged;

    public void Play(string title, string artist = "Artista", CoverImage? cover = null) =>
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

/// <summary>Troca a ordem dos bytes: basta para provar que o segredo não vai puro para o disco.</summary>
internal sealed class ReversingProtector : ISecretProtector
{
    public byte[] Protect(byte[] data) => [.. data.Reverse()];

    public byte[] Unprotect(byte[] data) => [.. data.Reverse()];
}
