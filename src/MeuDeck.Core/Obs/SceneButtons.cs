using MeuDeck.Core.Config;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Obs;

/// <summary>
/// Mantém os botões em dia com as cenas do OBS. Cada cena ganha um botão na primeira vez em que
/// aparece; excluir o botão é definitivo, porque a cena continua na lista das já conhecidas.
/// </summary>
internal static class SceneButtons
{
    private const string Violet = "#7048e8";

    /// <summary>Passa a acompanhar o OBS. Se não der para gravar, os botões que já existem seguem valendo.</summary>
    public static void Follow(ObsStudio obs, ConfigStore config, ILogger logger)
    {
        obs.SceneRenamed += (before, after) => Update(current => Rename(current, before, after));
        obs.StateChanged += () =>
        {
            if (obs.State is { Status: ObsStatus.Connected } state) Update(current => Sync(current, state));
        };

        void Update(Func<DeckConfig, DeckConfig> change)
        {
            try
            {
                config.Update(change);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "Não foi possível guardar os botões das cenas.");
            }
        }
    }

    private static DeckConfig Sync(DeckConfig config, ObsState obs)
    {
        var updated = LinkButtons(config, obs.Find);

        var known = updated.KnownScenes ?? [];
        var linked = updated.Pages.SelectMany(page => page.Buttons)
            .Select(button => button.Action).OfType<ObsSceneAction>().Select(action => action.Scene).ToHashSet();
        var added = obs.Scenes
            .Where(scene => !known.Contains(Key(scene)) && !known.Contains(scene.Name) && !linked.Contains(scene.Name))
            .Select(scene => new DeckButton(
                Guid.NewGuid().ToString("N"), scene.Name, "scene", Violet, new ObsSceneAction(scene.Name, scene.Id)))
            .ToList();
        updated = updated.AddButtons(added);

        // Ao atualizar o OBS, uma cena conhecida pelo nome passa a ser conhecida pelo identificador.
        var identified = obs.Scenes.Where(scene => scene.Id is not null).Select(scene => scene.Name).ToHashSet();
        List<string> nowKnown = [.. known.Except(identified).Union(obs.Scenes.Select(Key))];
        return nowKnown.SequenceEqual(known) ? updated : updated with { KnownScenes = nowKnown };
    }

    /// <summary>Acompanha uma renomeação feita no OBS, quando ele não informa identificadores.</summary>
    private static DeckConfig Rename(DeckConfig config, string before, string after)
    {
        var updated = LinkButtons(config, action =>
            action.SceneId is null && action.Scene == before ? new ObsScene(after) : null);
        return updated.KnownScenes?.Contains(before) == true
            ? updated with { KnownScenes = [.. updated.KnownScenes.Select(key => key == before ? after : key)] }
            : updated;
    }

    private static string Key(ObsScene scene) => scene.Id ?? scene.Name;

    /// <summary>Aponta os botões para o nome e o identificador atuais das cenas.</summary>
    private static DeckConfig LinkButtons(DeckConfig config, Func<ObsSceneAction, ObsScene?> find) => config.ChangeButtons(button =>
    {
        if (button.Action is not ObsSceneAction action || find(action) is not { } scene) return button;
        if (scene.Name == action.Scene && scene.Id == action.SceneId) return button;
        return button with
        {
            // O nome do botão acompanha a cena, a menos que a pessoa tenha escolhido outro.
            Name = button.Name == action.Scene ? scene.Name : button.Name,
            Action = new ObsSceneAction(scene.Name, scene.Id),
        };
    });
}
