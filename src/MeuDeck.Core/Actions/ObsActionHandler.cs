using System.Net.WebSockets;
using MeuDeck.Core.Config;
using MeuDeck.Core.Obs;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Actions;

/// <summary>O que as ações do OBS têm em comum: explicar por que ele não está pronto e o que deu errado.</summary>
public abstract class ObsActionHandler(ObsStudio obs, ILogger logger) : IActionHandler
{
    protected ObsStudio Obs => obs;

    public abstract ActionGroup Offers { get; }

    public abstract bool CanHandle(DeckAction action);

    public abstract ActionOffer Describe(DeckAction action);

    public abstract ButtonState GetState(DeckButton button);

    public async Task<ActionResult> ExecuteAsync(DeckAction action, Press press, CancellationToken cancellation)
    {
        var state = obs.State;
        if (state.Status != ObsStatus.Connected) return Refuse(Explain(state.Status));
        try
        {
            return await ExecuteAsync(action, press, state, cancellation);
        }
        catch (Exception ex) when (ex is ObsRequestException or WebSocketException or TimeoutException)
        {
            logger.LogWarning("O OBS não atendeu a {Acao}: {Motivo}", action, ex.Message);
            return Refuse(ex is TimeoutException
                ? "O OBS está demorando para responder. O que você pediu ainda pode acontecer."
                : "O OBS não aceitou. Tente de novo.");
        }
    }

    /// <summary>Só é chamado com o OBS conectado. As falhas da conversa com ele são explicadas à pessoa.</summary>
    protected abstract Task<ActionResult> ExecuteAsync(DeckAction action, Press press, ObsState state, CancellationToken cancellation);

    protected static ActionResult Refuse(string message) => new(false, message);

    protected static string Explain(ObsStatus status) => status switch
    {
        ObsStatus.Closed => "O OBS está fechado no PC.",
        ObsStatus.NotFound => "O OBS não foi encontrado no PC.",
        _ => "Falta um ajuste no OBS. A janela do MeuDeck, no PC, mostra qual.",
    };
}
