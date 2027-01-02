using System.Text.Json;
using MeuDeck.Core;
using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Editing;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Security;
using MeuDeck.DevHost;
using Microsoft.Extensions.Logging;

// Servidor do MeuDeck sem a parte do Windows, para desenvolver e testar o painel em qualquer sistema.
//   dotnet run --project tests/MeuDeck.DevHost -- [pasta de dados] [pasta do OBS]
// Cada linha da saída é um evento em JSON; comandos entram pela entrada padrão.

var folder = args.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "meudeck-dev");
var obsFolder = args.ElementAtOrDefault(1); // sem ela, nenhum OBS de verdade é tocado
var media = new DevMedia();
var fakeObs = new FakeObs();
var apps = new DevApps(target => Print("app-opened", target));
var network = new LanNetwork("dev", "Rede de desenvolvimento");
await using var runtime = new DeckRuntime(new DeckRuntimeOptions
{
    DataFolder = folder,
    MachineName = "PC-SALA",
    DiscoverAddresses = () => LanDiscovery.GetAddresses(_ => network),
    Protector = new NoProtection(),
    Notifier = new ConsoleNotifier(),
    CreateDesktopApps = _ => apps,
    CreateMediaPlayer = _ => media,
    WatchInterval = TimeSpan.FromMilliseconds(200),
    ObsRetryDelay = TimeSpan.FromSeconds(1),
    ReadObsSettings = () =>
        fakeObs.Port > 0 ? new ObsSettings.Ready(fakeObs.Port, "segredo")
        : obsFolder is not null ? ObsSettings.Read(obsFolder)
        : new ObsSettings.NotFound(),
    ConfigureLogging = logging => logging.AddFilter("Microsoft", LogLevel.Warning),
});

runtime.Networks.Allow(network);
runtime.Obs.StateChanged += () => Print("obs", $"{runtime.Obs.State.Status}; no ar: {runtime.Obs.State.ActiveScene}");
runtime.Hub.PhonesChanged += () => Print("phones", string.Join("; ", runtime.Hub.Phones.Select(phone => $"{phone.Name} ({phone.Address})")));
await StartAsync();

while (Console.ReadLine() is { } command)
{
    switch (command.Trim())
    {
        case "start": await StartAsync(); break;
        case "stop": await runtime.Server.StopAsync(); Print("stopped", ""); break;
        case "revoke":
            foreach (var device in runtime.Devices.Devices) runtime.Pairing.Remove(device.Id);
            Print("pin", runtime.Pairing.Pin);
            Print("revoked", "");
            break;
        case "new-pin": runtime.Pairing.RenewPin(); Print("pin", runtime.Pairing.Pin); break;
        case "spotify-open": media.Start(MediaMode.Spotify); Print("spotify", "open"); break;
        case "spotify-close": media.CloseSpotify(); Print("spotify", "closed"); break;
        case "video-open": media.Start(MediaMode.YouTube); Print("video", "open"); break;
        case "theme-set": runtime.Editor.Apply(new SetTheme("white")); Print("theme", ""); break;
        case "obs-open": await fakeObs.OpenAsync(); runtime.Obs.Reconnect(); break;
        case "obs-close": await fakeObs.CloseAsync(); break;
        case "obs-switch": await fakeObs.SwitchAsync("Câmera"); break;
        case "obs-delete": await fakeObs.DeleteAsync("Jogo"); Print("obs-deleted", ""); break;
        case "obs-undo": await fakeObs.UndoDeleteAsync("Jogo"); Print("obs-undone", ""); break;
        case "obs-mute": await fakeObs.MuteAsync("Mic/Aux", isMuted: true); Print("obs-muted", ""); break;
        case "obs-separate": await fakeObs.ChangeSettingAsync("Captura de jogo", "capture_audio", true); Print("obs-separated", ""); break;
        case "obs-join": await fakeObs.ChangeSettingAsync("Captura de jogo", "capture_audio", false); Print("obs-joined", ""); break;
        case "obs-live": await fakeObs.StartOutputAsync("Stream"); Print("obs-live", ""); break;
        case "obs-drop": await fakeObs.DropStreamAsync(); Print("obs-dropped", ""); break;
        case "obs-fail": fakeObs.StreamFails = true; Print("obs-failing", ""); break;
        case "obs-full-disk": fakeObs.NeverStarts = true; Print("obs-full", ""); break;
        case "apps-choose": runtime.Apps.Choose(DevApps.Choices); Print("apps", $"{runtime.Apps.All.Count}"); break;
        case "apps-clear": runtime.Apps.Choose([]); Print("apps", "0"); break;
        case "apps-close": apps.CloseAll(); Print("apps", "closed"); break;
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
