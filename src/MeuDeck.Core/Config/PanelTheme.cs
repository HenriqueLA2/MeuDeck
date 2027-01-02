namespace MeuDeck.Core.Config;

/// <summary>
/// A aparência do painel inteiro. O PC só guarda qual é: as cores e os desenhos vão junto com o painel do celular.
/// </summary>
public static class PanelTheme
{
    public const string Default = "black";

    /// <summary>O que a pessoa montou; ver <see cref="CustomTheme"/>.</summary>
    public const string Custom = "custom";

    private static readonly string[] _ready = [Default, "white", "sunset", "bonfire", "blocks", "future"];

    /// <summary>É um dos temas prontos.</summary>
    public static bool IsReady(string theme) => _ready.Contains(theme);
}

/// <summary>O tema que a pessoa montou no celular. Continua guardado enquanto ela usa um dos prontos.</summary>
/// <param name="Color">Cor do fundo. Com uma foto, é o tom dela, que aparece antes de ela chegar.</param>
/// <param name="Shape">Formato das teclas.</param>
/// <param name="Photo">Identificador da foto do fundo, ou nulo para só a cor.</param>
public sealed record CustomTheme(string Color, string Shape, string? Photo = null)
{
    private static readonly string[] _shapes = ["square", "rounded", "round"];

    public static bool IsShape(string text) => _shapes.Contains(text);
}
