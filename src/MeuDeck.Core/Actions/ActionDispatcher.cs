using MeuDeck.Core.Config;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Actions;

/// <summary>Resultado mostrado no celular depois de tocar em um botão.</summary>
public sealed record ActionResult(bool Ok, string? Message = null);

/// <summary>Executa um tipo de ação. Cada etapa do projeto acrescenta os seus.</summary>
public interface IActionHandler
{
    bool CanHandle(DeckAction action);

    Task<ActionResult> ExecuteAsync(DeckAction action, PairedDevice device, CancellationToken cancellation);

    /// <summary>O que a pessoa pode escolher, deste tipo, para uma tecla.</summary>
    ActionGroup Offers { get; }

    /// <summary>A mesma ação como ela aparece na lista, ainda que já não conste nela.</summary>
    ActionOffer Describe(DeckAction action);

    /// <summary>Aparência ao vivo do botão, ou nulo se ela nunca muda.</summary>
    ButtonState? GetState(DeckButton button) => null;

    /// <summary>Avisa que <see cref="GetState"/> passou a devolver outra coisa.</summary>
    event Action? StateChanged
    {
        add { }
        remove { }
    }
}

/// <summary>
/// Único caminho entre o celular e o PC. O celular informa apenas o identificador de um botão; a
/// ação sai sempre do config.json, nunca da mensagem recebida.
/// </summary>
public sealed class ActionDispatcher(
    ConfigStore config, IEnumerable<IActionHandler> handlers, ILogger<ActionDispatcher> logger)
{
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Informa cada toque aceito, para a janela do PC mostrar o último.</summary>
    public event Action<DeckButton, PairedDevice>? Pressed;

    public async Task<ActionResult> PressAsync(string? buttonId, PairedDevice device, CancellationToken cancellation)
    {
        if (buttonId is null || config.Current.FindButton(buttonId) is not { } button)
            return new ActionResult(false, "Este botão não existe mais no PC.");

        var handler = handlers.FirstOrDefault(candidate => candidate.CanHandle(button.Action));
        if (handler is null) return new ActionResult(false, "Esta versão do MeuDeck não conhece essa ação.");

        Pressed?.Invoke(button, device);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(ActionTimeout);
        try
        {
            return await handler.ExecuteAsync(button.Action, device, timeout.Token).WaitAsync(timeout.Token);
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
