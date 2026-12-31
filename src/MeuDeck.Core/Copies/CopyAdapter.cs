using MeuDeck.Core.Apps;

namespace MeuDeck.Core.Copies;

/// <summary>Um aplicativo que existe neste PC.</summary>
public sealed record AppHere(string Name, string Target);

/// <param name="Copy">A cópia, com os aplicativos apontando para onde eles estão neste PC.</param>
/// <param name="Missing">Os que não existem aqui. As teclas deles continuam, apagadas.</param>
/// <param name="Strangers">Programas que não estão no Menu Iniciar nem na lista atual: só a pessoa sabe se confia neles.</param>
public sealed record AdaptedCopy(PanelCopy Copy, IReadOnlyList<string> Missing, IReadOnlyList<CopiedApp> Strangers);

/// <summary>
/// Ajusta uma cópia aberta de um arquivo a este PC. O mesmo aplicativo pode estar em outra pasta, porque o nome da
/// pessoa faz parte de muitos caminhos, então vale também o nome dele no Menu Iniciar.
/// </summary>
public static class CopyAdapter
{
    /// <param name="exists">Diz se há um programa nesse caminho.</param>
    public static AdaptedCopy Adapt(
        PanelCopy copy, IReadOnlyList<AppHere> installed, IReadOnlyList<AllowedApp> allowed, Func<string, bool> exists)
    {
        List<CopiedApp> apps = [];
        List<string> missing = [];
        List<CopiedApp> strangers = [];
        foreach (var app in copy.Apps)
        {
            if (installed.Any(here => Same(here.Target, app.Target)) || allowed.Any(here => Same(here.Target, app.Target)))
            {
                apps.Add(app);
            }
            else if (installed.FirstOrDefault(here => Same(here.Name, app.Name)) is { } renamed)
            {
                apps.Add(app with { Target = renamed.Target });
            }
            else if (exists(app.Target))
            {
                apps.Add(app);
                strangers.Add(app);
            }
            else
            {
                missing.Add(app.Name);
            }
        }
        return new AdaptedCopy(copy with { Apps = apps }, missing, strangers);
    }

    private static bool Same(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);
}
