namespace MeuDeck.Core.Config;

/// <summary>
/// Leva um painel antigo para a versão atual sem mexer no que a pessoa já tem. Cada passo roda
/// uma única vez: um botão pronto que for excluído depois não volta.
/// </summary>
internal static class ConfigUpgrade
{
    /// <summary>Sem nada a mudar, devolve a mesma configuração.</summary>
    public static DeckConfig Apply(DeckConfig config)
    {
        var updated = Repair(config);
        if (updated.Version < 2) updated = AddMissing(updated, DefaultButtons.Playback);
        if (updated.Version < 5) updated = AddVolumeAndMode(updated);
        return updated.Version < DeckConfig.CurrentVersion ? updated with { Version = DeckConfig.CurrentVersion } : updated;
    }

    private static DeckConfig AddMissing(DeckConfig config, IReadOnlyList<DeckButton> buttons)
    {
        var missing = buttons.Where(button => config.FindButton(button.Id) is null).ToList();
        return config.ChangePage(config.Pages[0].Id, first => first with { Buttons = [.. missing, .. first.Buttons] });
    }

    /// <summary>Entram junto das teclas do Spotify. Quem já tirou todas elas não quer mais três.</summary>
    private static DeckConfig AddVolumeAndMode(DeckConfig config) =>
        config.Pages.SelectMany(page => page.Buttons).Any(button => button.Action is MediaAction)
            ? config.AddButtons(DefaultButtons.VolumeAndMode, near: typeof(MediaAction))
            : config;

    /// <summary>
    /// Acerta o que uma edição à mão pode deixar para trás. O celular edita pelos identificadores, então
    /// eles não podem se repetir, e precisa de ao menos uma página onde pôr as teclas.
    /// </summary>
    private static DeckConfig Repair(DeckConfig config)
    {
        if (config.Pages.Count == 0) return config with { Pages = [DeckPage.CreateMain([])] };

        var pages = config.Pages.Select(page => page.Id).ToList();
        var buttons = config.Pages.SelectMany(page => page.Buttons).Select(button => button.Id).ToList();
        if (pages.Distinct().Count() == pages.Count && buttons.Distinct().Count() == buttons.Count) return config;

        var known = new HashSet<string>();
        return config with
        {
            Pages = [.. config.Pages.Select(page => page with
            {
                Id = Unique($"p:{page.Id}", page.Id),
                Buttons = [.. page.Buttons.Select(button => button with { Id = Unique($"b:{button.Id}", button.Id) })],
            })],
        };

        string Unique(string entry, string id) => known.Add(entry) ? id : Guid.NewGuid().ToString("N");
    }
}
