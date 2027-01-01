using MeuDeck.Core.Config;
using MeuDeck.Core.Obs;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Actions;

public sealed class ObsSceneActionHandler(ObsStudio obs, ILogger<ObsSceneActionHandler> logger) : ObsActionHandler(obs, logger)
{
    public override ActionGroup Offers
    {
        get
        {
            var state = Obs.State;
            return new("Cenas do OBS", [.. state.Scenes.Select(scene => SceneButtons.CreateOffer(scene, state.Collection))], state.Status switch
            {
                ObsStatus.Connected => null,
                ObsStatus.Closed => "Abra o OBS no PC para escolher uma cena.",
                _ => Explain(state.Status),
            });
        }
    }

    public override bool CanHandle(DeckAction action) => action is ObsSceneAction;

    public override ActionOffer Describe(DeckAction action)
    {
        var target = (ObsSceneAction)action;
        return SceneButtons.CreateOffer(Obs.State.Find(target) ?? new ObsScene(target.Scene, target.SceneId), target.Collection);
    }

    public override ButtonState GetState(DeckButton button)
    {
        var state = Obs.State;
        var scene = state.Find((ObsSceneAction)button.Action);
        return new ButtonState { Available = scene is not null, Active = scene is null ? null : scene.Name == state.ActiveScene };
    }

    protected override async Task<ActionResult> ExecuteAsync(DeckAction action, Press press, ObsState state, CancellationToken cancellation)
    {
        var target = (ObsSceneAction)action;
        if (state.Find(target) is not { } scene) return Refuse($"A cena \"{target.Scene}\" não está no OBS agora.");
        await Obs.SwitchSceneAsync(scene, cancellation);
        return new ActionResult(true);
    }
}
