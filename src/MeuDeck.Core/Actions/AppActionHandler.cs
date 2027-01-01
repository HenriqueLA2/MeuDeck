using MeuDeck.Core.Apps;
using MeuDeck.Core.Config;

namespace MeuDeck.Core.Actions;

public sealed class AppActionHandler(AllowedApps apps, IDesktopApps desktop, OpenApps open) : IActionHandler
{
    public ActionGroup Offers => new(
        "Aplicativos", [.. apps.All.Select(CreateOffer)], "Para ter outros aqui, use Escolher aplicativos na janela do MeuDeck, no PC.");

    public bool CanHandle(DeckAction action) => action is AppAction;

    public ActionOffer Describe(DeckAction action)
    {
        var id = ((AppAction)action).App;
        return CreateOffer(apps.Find(id) ?? new AllowedApp(id, "Aplicativo fora da lista", ""));
    }

    public async Task<ActionResult> ExecuteAsync(DeckAction action, Press press, CancellationToken cancellation)
    {
        // O botão só guarda um identificador. O que ele abre sai sempre da lista feita no PC.
        if (apps.Find(((AppAction)action).App) is not { } app)
            return new ActionResult(false, "Este aplicativo não está mais na lista do PC.");

        var result = await desktop.OpenAsync(app, cancellation);
        open.Refresh();
        return result switch
        {
            AppOpening.Opened or AppOpening.BroughtToFront => new ActionResult(true),
            AppOpening.NeedsConfirmation => new ActionResult(true, $"O Windows pediu uma confirmação no PC para abrir {app.Name}."),
            AppOpening.StuckBehind => new ActionResult(false, $"{app.Name} está aberto, mas o Windows não deixou a janela vir para a frente."),
            AppOpening.NotFound => new ActionResult(false, $"O PC não encontrou {app.Name}. Ele pode ter sido desinstalado."),
            AppOpening.Cancelled => new ActionResult(false, $"A abertura de {app.Name} foi recusada no PC."),
            _ => new ActionResult(false, $"O PC não conseguiu abrir {app.Name}."),
        };
    }

    public ButtonState GetState(DeckButton button)
    {
        var id = ((AppAction)button.Action).App;
        var isAllowed = apps.Find(id) is not null;
        return new ButtonState
        {
            Available = isAllowed,
            // Quem escolheu outro desenho para a tecla fica com ele.
            IconImage = button.Icon == AppButtons.AppIcon ? apps.IconOf(id)?.Path : null,
            Open = isAllowed ? open.IsOpen(id) : null,
        };
    }

    private ActionOffer CreateOffer(AllowedApp app) => AppButtons.CreateOffer(app) with { IconImage = apps.IconOf(app.Id)?.Path };
}
