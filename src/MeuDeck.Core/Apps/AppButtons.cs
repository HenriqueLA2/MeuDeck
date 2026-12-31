using MeuDeck.Core.Config;

namespace MeuDeck.Core.Apps;

/// <summary>
/// Um aplicativo que entra na lista ganha um botão; um que sai leva os seus junto. Se a pessoa o marcar de novo,
/// eles voltam como eram: com o nome, a cor, o ícone e o lugar que ela escolheu.
/// </summary>
internal sealed class AppButtons
{
    /// <summary>Ícone que o painel troca pelo do próprio aplicativo.</summary>
    public const string AppIcon = "app";
    private const string Graphite = "#48515e";

    private readonly List<(string Target, DeckButton Button, ButtonPlace Place)> _removed = [];

    public static ActionOffer CreateOffer(AllowedApp app) => new($"app:{app.Id}", new AppAction(app.Id), app.Name, AppIcon, Graphite);

    public DeckConfig Apply(DeckConfig config, AppsChange change)
    {
        var updated = Remove(config, change.Removed);
        List<DeckButton> added = [];
        foreach (var app in change.Added)
        {
            var returning = _removed.Where(item => item.Target.Equals(app.Target, StringComparison.OrdinalIgnoreCase)).ToList();
            // Ao voltar para a lista, o aplicativo recebe outro identificador.
            foreach (var (_, button, place) in returning) updated = updated.PutBack(button with { Action = new AppAction(app.Id) }, place);
            if (returning.Count == 0) added.Add(CreateOffer(app).CreateButton());
            _removed.RemoveAll(returning.Contains);
        }
        return updated.AddButtons(added);
    }

    private DeckConfig Remove(DeckConfig config, IReadOnlyList<AllowedApp> apps)
    {
        foreach (var app in apps)
        {
            _removed.RemoveAll(item => item.Target.Equals(app.Target, StringComparison.OrdinalIgnoreCase));
            _removed.AddRange(config.ButtonsOf(app.Id).Select(button => (app.Target, button, config.PlaceOf(button))));
        }
        var ids = apps.Select(app => app.Id).ToHashSet();
        return config.ChangeButtons(button => button.Action is AppAction action && ids.Contains(action.App) ? null : button);
    }
}
