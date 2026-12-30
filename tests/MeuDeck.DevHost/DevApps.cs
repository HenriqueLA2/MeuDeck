using System.Collections.Concurrent;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Images;

namespace MeuDeck.DevHost;

/// <summary>Aplicativos de mentira: "abrir" só anota, e o que foi aberto passa a constar como aberto.</summary>
internal sealed class DevApps(Action<string> opened) : IDesktopApps
{
    private readonly ConcurrentDictionary<string, byte> _open = new();

    public static IReadOnlyList<AppChoice> Choices { get; } =
    [
        new("Navegador", "navegador.exe", DrawIcon(0xFF1A9FFF, 0xFFFFFFFF)),
        new("Bate-papo", "bate-papo.exe", DrawIcon(0xFF5865F2, 0xFFFFFFFF)),
        new("Editor de vídeo", "editor.exe", null),
    ];

    public void CloseAll() => _open.Clear();

    public Task<AppOpening> OpenAsync(AllowedApp app, CancellationToken cancellation)
    {
        opened(app.Target);
        return Task.FromResult(_open.TryAdd(app.Target, 0) ? AppOpening.Opened : AppOpening.BroughtToFront);
    }

    public IReadOnlySet<string> FindOpen(IReadOnlyList<AllowedApp> apps) =>
        apps.Where(app => _open.ContainsKey(app.Target)).Select(app => app.Id).ToHashSet();

    /// <summary>Um anel dentro de um círculo, com o resto transparente como em um ícone de verdade.</summary>
    private static PanelImage DrawIcon(uint background, uint foreground) => DevImage.Draw(128, (x, y) =>
        !DevImage.IsInside(x - 64, y - 64, 62) ? 0
        : DevImage.IsInside(x - 64, y - 64, 40) && !DevImage.IsInside(x - 64, y - 64, 22) ? foreground
        : background);
}
