using MeuDeck.Core.Config;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Actions;

/// <summary>Resultado mostrado no celular depois de tocar em um botão.</summary>
/// <param name="NeedsConfirmation">Nada aconteceu ainda: a pessoa precisa tocar de novo, e a mensagem diz para quê.</param>
public sealed record ActionResult(bool Ok, string? Message = null, bool NeedsConfirmation = false)
{
    public static ActionResult AskAgain(string message) => new(false, message, NeedsConfirmation: true);
}

/// <summary>Um toque em um botão.</summary>
/// <param name="IsConfirmed">É o segundo toque, depois de o PC ter pedido por ele.</param>
public sealed record Press(PairedDevice Device, bool IsConfirmed = false);

/// <summary>Executa um tipo de ação.</summary>
public interface IActionHandler
{
    bool CanHandle(DeckAction action);

    Task<ActionResult> ExecuteAsync(DeckAction action, Press press, CancellationToken cancellation);

    /// <summary>O que a pessoa pode escolher, deste tipo, para uma tecla.</summary>
    ActionGroup Offers { get; }

    /// <summary>A mesma ação como ela aparece na lista, ainda que já não conste nela.</summary>
    ActionOffer Describe(DeckAction action);

    /// <summary>Aparência ao vivo do botão, ou nulo se ela nunca muda.</summary>
    ButtonState? GetState(DeckButton button) => null;
}

/// <summary>
/// Único caminho entre o celular e o PC. O celular informa apenas o identificador de um botão; a
/// ação sai sempre do arquivo do painel, no PC, nunca da mensagem recebida.
/// </summary>
public sealed class ActionDispatcher(
    ConfigStore config, IEnumerable<IActionHandler> handlers, ILogger<ActionDispatcher> logger)
{
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Informa cada toque aceito, para a janela do PC mostrar o último.</summary>
    public event Action<DeckButton, PairedDevice>? Pressed;

    public async Task<ActionResult> PressAsync(string? buttonId, Press press, CancellationToken cancellation)
    {
        if (buttonId is null || config.Current.FindButton(buttonId) is not { } button)
            return new ActionResult(false, "Este botão não existe mais no PC.");

        var handler = handlers.FirstOrDefault(candidate => candidate.CanHandle(button.Action));
        if (handler is null) return new ActionResult(false, "Esta versão do MeuDeck não conhece essa ação.");

        Pressed?.Invoke(button, press.Device);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(ActionTimeout);
        try
        {
            return await handler.ExecuteAsync(button.Action, press, timeout.Token).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new ActionResult(false, "O PC demorou demais para responder.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "A ação do botão {Botao} falhou.", button.Name);
            return new ActionResult(false, "A ação falhou no PC. Veja o diagnóstico no menu da bandeja.");
        }
    }
}
