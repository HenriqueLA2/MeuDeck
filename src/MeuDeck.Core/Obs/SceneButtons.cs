using MeuDeck.Core.Config;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Obs;

/// <summary>
/// Mantém os botões em dia com as cenas do OBS. Cada cena ganha um botão na primeira vez em que aparece, e
/// ele sai quando a cena é apagada. Excluir o botão é definitivo, porque a cena continua entre as conhecidas.
/// </summary>
internal sealed class SceneButtons
{
    private const string Violet = "#7048e8";

    private readonly ConfigStore _config;
    private readonly ILogger _logger;
    /// <summary>Botões de cenas apagadas, para voltarem como eram se a pessoa desfizer isso no OBS.</summary>
    private readonly List<(DeckButton Button, ButtonPlace Place)> _removed = [];

    /// <summary>Passa a acompanhar o OBS. Se não der para gravar, os botões que já existem seguem valendo.</summary>
    public SceneButtons(ObsStudio obs, ConfigStore config, ILogger<SceneButtons> logger)
    {
        (_config, _logger) = (config, logger);
        obs.SceneRenamed += (before, after) => Update(current => Rename(current, before, after));
        obs.StateChanged += () =>
        {
            if (obs.State is { Status: ObsStatus.Connected } state) Update(current => Sync(current, state));
        };
        obs.ScenesSettled += () => Update(current => RemoveDeleted(current, obs.State));
    }

    public static ActionOffer CreateOffer(ObsScene scene, string? collection) =>
        new($"scene:{Key(scene)}", new ObsSceneAction(scene.Name, scene.Id, collection), scene.Name, "scene", Violet);

    private void Update(Func<DeckConfig, DeckConfig> change)
    {
        try
        {
            _config.Update(change);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Não foi possível guardar os botões das cenas.");
        }
    }

    private DeckConfig Sync(DeckConfig config, ObsState obs)
    {
        var updated = LinkButtons(config, obs.Find, obs.Collection);

        var known = updated.KnownScenes ?? [];
        var linked = updated.Pages.SelectMany(page => page.Buttons)
            .Select(button => button.Action).OfType<ObsSceneAction>().Select(action => action.Scene).ToHashSet();
        var arrived = obs.Scenes
            .Where(scene => !known.Contains(Key(scene)) && !known.Contains(scene.Name) && !linked.Contains(scene.Name)).ToList();
        var returning = _removed
            .Where(item => updated.FindButton(item.Button.Id) is null && arrived.Exists(scene => Shows(item.Button, scene))).ToList();
        foreach (var (button, place) in returning) updated = updated.PutBack(button, place);
        var added = arrived.Where(scene => !returning.Exists(item => Shows(item.Button, scene)))
            .Select(scene => CreateOffer(scene, obs.Collection).CreateButton()).ToList();
        updated = LinkButtons(updated.AddButtons(added), obs.Find, obs.Collection);

        // Ao atualizar o OBS, uma cena conhecida pelo nome passa a ser conhecida pelo identificador.
        var identified = obs.Scenes.Where(scene => scene.Id is not null).Select(scene => scene.Name).ToHashSet();
        List<string> nowKnown = [.. known.Except(identified).Union(obs.Scenes.Select(Key))];
        return nowKnown.SequenceEqual(known) ? updated : updated with { KnownScenes = nowKnown };
    }

    /// <summary>Tira os botões das cenas que foram apagadas. As de outra coleção só esperam por ela.</summary>
    private DeckConfig RemoveDeleted(DeckConfig config, ObsState obs)
    {
        var deleted = config.Pages.SelectMany(page => page.Buttons)
            .Where(button => button.Action is ObsSceneAction action && obs.IsDeleted(action)).ToList();
        if (deleted.Count == 0) return config;

        _logger.LogInformation("Cenas apagadas no OBS, com {Total} teclas no painel.", deleted.Count);
        foreach (var button in deleted)
        {
            _removed.RemoveAll(item => item.Button.Id == button.Id);
            _removed.Add((button, config.PlaceOf(button)));
        }
        // Deixam de ser conhecidas: uma cena que voltar tem direito a uma tecla.
        var forgotten = deleted.Select(button => (ObsSceneAction)button.Action)
            .SelectMany(action => new[] { action.SceneId, action.Scene }).ToHashSet();
        return config.ChangeButtons(button => deleted.Contains(button) ? null : button) with
        {
            KnownScenes = [.. (config.KnownScenes ?? []).Where(key => !forgotten.Contains(key))],
        };
    }

    /// <summary>Acompanha uma renomeação feita no OBS, quando ele não informa identificadores.</summary>
    private static DeckConfig Rename(DeckConfig config, string before, string after)
    {
        var updated = LinkButtons(
            config, action => action.SceneId is null && action.Scene == before ? new ObsScene(after) : null, collection: null);
        return updated.KnownScenes?.Contains(before) == true
            ? updated with { KnownScenes = [.. updated.KnownScenes.Select(key => key == before ? after : key)] }
            : updated;
    }

    private static string Key(ObsScene scene) => scene.Id ?? scene.Name;

    private static bool Shows(DeckButton button, ObsScene scene) =>
        button.Action is ObsSceneAction action && (action.Scene == scene.Name || (scene.Id is not null && action.SceneId == scene.Id));

    /// <summary>Aponta os botões para o nome, o identificador e a coleção atuais das cenas.</summary>
    private static DeckConfig LinkButtons(DeckConfig config, Func<ObsSceneAction, ObsScene?> find, string? collection) =>
        config.ChangeButtons(button =>
        {
            if (button.Action is not ObsSceneAction action || find(action) is not { } scene) return button;
            var current = new ObsSceneAction(scene.Name, scene.Id, collection ?? action.Collection);
            if (current == action) return button;
            return button with
            {
                // O nome do botão acompanha a cena, a menos que a pessoa tenha escolhido outro.
                Name = button.Name == action.Scene ? scene.Name : button.Name,
                Action = current,
            };
        });
}
