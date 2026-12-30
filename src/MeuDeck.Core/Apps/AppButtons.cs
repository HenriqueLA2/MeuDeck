using MeuDeck.Core.Config;

namespace MeuDeck.Core.Apps;

/// <summary>Um aplicativo que entra na lista ganha um botão; um que sai leva os seus junto.</summary>
internal static class AppButtons
{
    /// <summary>Ícone que o painel troca pelo do próprio aplicativo.</summary>
    public const string AppIcon = "app";
    private const string Graphite = "#48515e";

    public static ActionOffer CreateOffer(AllowedApp app) => new($"app:{app.Id}", new AppAction(app.Id), app.Name, AppIcon, Graphite);

    public static DeckConfig Apply(DeckConfig config, AppsChange change)
    {
        var removed = change.Removed.Select(app => app.Id).ToHashSet();
        return config
            .ChangeButtons(button => button.Action is AppAction action && removed.Contains(action.App) ? null : button)
            .AddButtons([.. change.Added.Select(app => CreateOffer(app).CreateButton())]);
    }
}
