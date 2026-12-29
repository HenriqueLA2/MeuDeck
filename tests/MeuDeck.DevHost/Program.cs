using System.Text.Json;
using MeuDeck.Core;
using MeuDeck.Core.Actions;
using MeuDeck.Core.Network;
using MeuDeck.Core.Security;
using MeuDeck.DevHost;
using Microsoft.Extensions.Logging;

// Servidor do MeuDeck sem a parte do Windows, para desenvolver e testar o painel em qualquer sistema.
//   dotnet run --project tests/MeuDeck.DevHost -- [pasta de dados]
// Cada linha da saída é um evento em JSON; comandos entram pela entrada padrão.

var folder = args.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "meudeck-dev");
var spotify = new DevSpotify();
var network = new LanNetwork("dev", "Rede de desenvolvimento");
await using var runtime = new DeckRuntime(new DeckRuntimeOptions
{
    DataFolder = folder,
    MachineName = "PC-SALA",
    DiscoverAddresses = () => LanDiscovery.GetAddresses(_ => network),
    Protector = new NoProtection(),
    Notifier = new ConsoleNotifier(),
    CreateSpotifyPlayer = _ => spotify,
    ConfigureLogging = logging => logging.AddFilter("Microsoft", LogLevel.Warning),
});

runtime.Networks.Allow(network);
runtime.Hub.PhonesChanged += () => Print("phones", string.Join("; ", runtime.Hub.Phones.Select(phone => $"{phone.Name} ({phone.Address})")));
await StartAsync();

while (Console.ReadLine() is { } command)
{
    switch (command.Trim())
    {
        case "start": await StartAsync(); break;
        case "stop": await runtime.Server.StopAsync(); Print("stopped", ""); break;
        case "revoke": foreach (var device in runtime.Devices.Devices) runtime.Devices.Revoke(device.Id); Print("revoked", ""); break;
        case "new-pin": runtime.Pairing.RenewPin(); Print("pin", runtime.Pairing.Pin); break;
        case "spotify-open": spotify.Open(); Print("spotify", "open"); break;
        case "spotify-close": spotify.Close(); Print("spotify", "closed"); break;
        case "exit": return;
    }
}

async Task StartAsync()
{
    await runtime.Server.StartAsync(exposeToLan: true);
    foreach (var address in runtime.Lan.Addresses) Print("url", runtime.UrlFor(address));
    Print("pin", runtime.Pairing.Pin);
    Print("ready", $"https://localhost:{runtime.Server.Port}");
}

static void Print(string name, string value) => Console.WriteLine(JsonSerializer.Serialize(new { name, value }));

file sealed class ConsoleNotifier : IDesktopNotifier
{
    public void Notify(string title, string message) =>
        Console.WriteLine(JsonSerializer.Serialize(new { name = "notification", value = message }));
}

/// <summary>Só para desenvolvimento: grava os segredos sem criptografia.</summary>
file sealed class NoProtection : ISecretProtector
{
    public byte[] Protect(byte[] data) => data;

    public byte[] Unprotect(byte[] data) => data;
}
