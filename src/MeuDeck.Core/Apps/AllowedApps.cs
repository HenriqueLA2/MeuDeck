using MeuDeck.Core.Config;
using MeuDeck.Core.Images;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Apps;

/// <summary>Um aplicativo que a pessoa, no PC, permitiu que o celular abra.</summary>
/// <param name="Id">O que os botões conhecem. Não revela qual é o programa nem onde ele está.</param>
/// <param name="Target">Como o sistema encontra o aplicativo. Não sai do PC.</param>
public sealed record AllowedApp(string Id, string Name, string Target);

/// <summary>Um aplicativo marcado na janela do PC.</summary>
public sealed record AppChoice(string Name, string Target, PanelImage? Icon);

public sealed record AppsChange(IReadOnlyList<AllowedApp> Added, IReadOnlyList<AllowedApp> Removed);

internal sealed record AppsFile(int Version, IReadOnlyList<AllowedApp> Apps)
{
    public const int CurrentVersion = 1;
}

/// <summary>
/// Os aplicativos que o celular pode abrir. Ficam em um arquivo próprio, o apps.json, porque o
/// config.json guarda os botões, que também mudam pelo celular. Nesta lista, só o PC mexe.
/// </summary>
public sealed class AllowedApps
{
    private readonly JsonFile<AppsFile> _file;
    private readonly string _iconFolder;
    private readonly ILogger _logger;
    private volatile IReadOnlyDictionary<string, PanelImage> _icons;

    public AllowedApps(string folder, ILogger<AllowedApps> logger)
    {
        _logger = logger;
        _file = new JsonFile<AppsFile>(Path.Combine(folder, "apps.json"), AppsFile.CurrentVersion, logger);
        _iconFolder = Path.Combine(folder, "icons");
        All = _file.Load()?.Apps ?? [];
        _icons = ReadIcons();
    }

    public IReadOnlyList<AllowedApp> All { get; private set; }

    /// <summary>O que se perdeu ao abrir o arquivo, em uma frase para a pessoa, ou nulo.</summary>
    public string? Loss => _file.Loss;

    public event Action<AppsChange>? Changed;

    public AllowedApp? Find(string id) => All.FirstOrDefault(app => app.Id == id);

    /// <summary>Nulo se o aplicativo não tiver ícone; o painel mostra um desenho genérico.</summary>
    public PanelImage? IconOf(string appId) => _icons.GetValueOrDefault(appId);

    public PanelImage? FindIcon(string imageId) => _icons.Values.FirstOrDefault(icon => icon.Id == imageId);

    /// <summary>Troca a lista pela escolha feita no PC. Quem continua nela mantém o identificador e os botões.</summary>
    public void Choose(IReadOnlyList<AppChoice> choices)
    {
        var before = All;
        List<AllowedApp> after = [];
        Directory.CreateDirectory(_iconFolder);
        foreach (var choice in choices.DistinctBy(choice => choice.Target, StringComparer.OrdinalIgnoreCase))
        {
            var known = before.FirstOrDefault(app => app.Target.Equals(choice.Target, StringComparison.OrdinalIgnoreCase));
            var app = new AllowedApp(known?.Id ?? Guid.NewGuid().ToString("N"), choice.Name, choice.Target);
            if (choice.Icon is { } icon) File.WriteAllBytes(IconPath(app.Id), icon.Content);
            after.Add(app);
        }
        _file.Save(new AppsFile(AppsFile.CurrentVersion, after));
        All = after;
        _icons = ReadIcons();

        var change = new AppsChange(
            [.. after.Where(app => before.All(old => old.Id != app.Id))],
            [.. before.Where(app => after.All(current => current.Id != app.Id))]);
        foreach (var app in change.Removed) File.Delete(IconPath(app.Id));
        _logger.LogInformation(
            "Aplicativos permitidos: {Total} ({Novos} a mais, {Retirados} a menos).",
            after.Count, change.Added.Count, change.Removed.Count);
        Changed?.Invoke(change);
    }

    private string IconPath(string appId) => Path.Combine(_iconFolder, appId + ".png");

    private Dictionary<string, PanelImage> ReadIcons()
    {
        var icons = new Dictionary<string, PanelImage>();
        foreach (var app in All)
        {
            try
            {
                if (PanelImage.TryCreate(File.ReadAllBytes(IconPath(app.Id))) is { } icon) icons[app.Id] = icon;
            }
            catch (IOException)
            {
                // Sem o arquivo, ou com ele em uso, a tecla só perde o desenho.
            }
        }
        return icons;
    }
}
