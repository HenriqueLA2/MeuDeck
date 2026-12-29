using System.Net.WebSockets;
using MeuDeck.Core.Config;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Actions;

public sealed class ObsSceneActionHandler : IActionHandler
{
    private readonly ObsStudio _obs;
    private readonly ILogger _logger;

    public ObsSceneActionHandler(ObsStudio obs, ILogger<ObsSceneActionHandler> logger)
    {
        (_obs, _logger) = (obs, logger);
        obs.StateChanged += () => StateChanged?.Invoke();
    }

    public event Action? StateChanged;

    public bool CanHandle(DeckAction action) => action is ObsSceneAction;

    public async Task<ActionResult> ExecuteAsync(DeckAction action, PairedDevice device, CancellationToken cancellation)
    {
        var target = (ObsSceneAction)action;
        var state = _obs.State;
        if (state.Status != ObsStatus.Connected) return new ActionResult(false, Explain(state.Status));
        if (state.Find(target) is not { } scene)
            return new ActionResult(false, $"A cena \"{target.Scene}\" não está no OBS agora.");
        try
        {
            await _obs.SwitchSceneAsync(scene, cancellation);
            return new ActionResult(true);
        }
        catch (Exception ex) when (ex is ObsRequestException or WebSocketException or TimeoutException)
        {
            _logger.LogWarning("Troca para a cena {Cena} sem sucesso: {Motivo}", scene.Name, ex.Message);
            return new ActionResult(false, "O OBS não trocou de cena. Tente de novo.");
        }
    }

    public ButtonState GetState(DeckAction action)
    {
        var state = _obs.State;
        var scene = state.Find((ObsSceneAction)action);
        return new ButtonState { Available = scene is not null, Active = scene is null ? null : scene.Name == state.ActiveScene };
    }

    private static string Explain(ObsStatus status) => status switch
    {
        ObsStatus.Closed => "O OBS está fechado no PC.",
        ObsStatus.NotFound => "O OBS não foi encontrado no PC.",
        _ => "Falta um ajuste no OBS. A janela do MeuDeck, no PC, mostra qual.",
    };
}
