using MeuDeck.Core.Config;
using MeuDeck.Core.Security;

namespace MeuDeck.Core.Actions;

/// <summary>Mostra um aviso na tela do PC.</summary>
public interface IDesktopNotifier
{
    void Notify(string title, string message);
}

public sealed class TestActionHandler(IDesktopNotifier notifier) : IActionHandler
{
    public ActionGroup Offers { get; } = new("Outras", [DefaultButtons.TestOffer]);

    public bool CanHandle(DeckAction action) => action is TestAction;

    public ActionOffer Describe(DeckAction action) => DefaultButtons.TestOffer;

    public Task<ActionResult> ExecuteAsync(DeckAction action, PairedDevice device, CancellationToken cancellation)
    {
        notifier.Notify("Conexão funcionando", $"Toque recebido de {device.Name}.");
        return Task.FromResult(new ActionResult(true, "O PC recebeu o toque."));
    }
}
