namespace MeuDeck.Core.Config;

/// <summary>
/// Leva um config.json antigo para a versão atual sem mexer no que a pessoa já tem. Cada passo roda
/// uma única vez: um botão pronto que for excluído depois não volta.
/// </summary>
internal static class ConfigUpgrade
{
    public static DeckConfig Apply(DeckConfig config)
    {
        if (config.Version < 2) config = AddToFirstPage(config, DefaultButtons.Spotify);
        return config with { Version = Math.Max(config.Version, DeckConfig.CurrentVersion) };
    }

    private static DeckConfig AddToFirstPage(DeckConfig config, IReadOnlyList<DeckButton> buttons)
    {
        var missing = buttons.Where(button => config.FindButton(button.Id) is null).ToList();
        if (config.Pages.Count == 0) return config with { Pages = [new DeckPage("main", "Principal", missing)] };

        var first = config.Pages[0];
        return config with { Pages = [first with { Buttons = [.. missing, .. first.Buttons] }, .. config.Pages.Skip(1)] };
    }
}
