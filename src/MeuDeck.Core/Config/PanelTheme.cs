namespace MeuDeck.Core.Config;

/// <summary>
/// A aparência do painel inteiro. O PC só guarda qual é: as cores e os desenhos vão junto com o painel do celular.
/// </summary>
public static class PanelTheme
{
    public const string Default = "black";

    private static readonly string[] _all = [Default, "white", "sunset", "bonfire", "blocks", "future"];

    public static bool Exists(string theme) => _all.Contains(theme);
}
