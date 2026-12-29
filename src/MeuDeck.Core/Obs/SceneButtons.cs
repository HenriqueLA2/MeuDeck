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
        var linked = Buttons(updated).Select(item => item.Action.Scene).ToHashSet();
        var added = obs.Scenes
            .Where(scene => !known.Contains(Key(scene)) && !known.Contains(scene.Name) && !linked.Contains(scene.Name))
            .Select(scene => new DeckButton(
                Guid.NewGuid().ToString("N"), scene.Name, "scene", Violet, new ObsSceneAction(scene.Name, scene.Id)))
            .ToList();
        if (added.Count > 0) updated = AddToFirstPage(updated, added);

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

    private static IEnumerable<(DeckButton Button, ObsSceneAction Action)> Buttons(DeckConfig config) =>
        from page in config.Pages
        from button in page.Buttons
        let action = button.Action as ObsSceneAction
        where action is not null
        select (button, action);

    /// <summary>Aponta os botões para o nome e o identificador atuais das cenas.</summary>
    private static DeckConfig LinkButtons(DeckConfig config, Func<ObsSceneAction, ObsScene?> find)
    {
        var changes = new Dictionary<string, DeckButton>();
        foreach (var (button, action) in Buttons(config))
        {
            if (find(action) is not { } scene || (scene.Name == action.Scene && scene.Id == action.SceneId)) continue;
            // O nome do botão acompanha a cena, a menos que a pessoa tenha escolhido outro.
            var name = button.Name == action.Scene ? scene.Name : button.Name;
            changes[button.Id] = button with { Name = name, Action = new ObsSceneAction(scene.Name, scene.Id) };
        }
        if (changes.Count == 0) return config;
        return config with
        {
            Pages = [.. config.Pages.Select(page => page with
            {
                Buttons = [.. page.Buttons.Select(button => changes.GetValueOrDefault(button.Id, button))],
            })],
        };
    }

    private static DeckConfig AddToFirstPage(DeckConfig config, List<DeckButton> added)
    {
        if (config.Pages.Count == 0) return config with { Pages = [new DeckPage("main", "Principal", added)] };
        var first = config.Pages[0];
        // O botão de teste fica por último enquanto estiver lá.
        var end = first.Buttons is [.., { Action: TestAction }] ? first.Buttons.Count - 1 : first.Buttons.Count;
        var buttons = first.Buttons.ToList();
        buttons.InsertRange(end, added);
        return config with { Pages = [first with { Buttons = buttons }, .. config.Pages.Skip(1)] };
    }
}
