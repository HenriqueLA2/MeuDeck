namespace MeuDeck.Core.Apps;

/// <summary>Um aplicativo, como o Windows o conhece.</summary>
/// <param name="UserModelId">Código dele no Menu Iniciar, que muitas janelas também informam. Nulo se for um .exe avulso.</param>
/// <param name="Executable">Programa que o atalho abre. Nulo nos aplicativos da Microsoft Store.</param>
/// <param name="HasArguments">O atalho passa argumentos ao programa.</param>
public sealed record AppIdentity(string? UserModelId, string? Executable, bool HasArguments = false);

/// <summary>De quem é uma janela aberta.</summary>
/// <param name="UserModelId">Código informado pela janela ou pelo pacote da Microsoft Store. Muitos programas não informam.</param>
public sealed record WindowOwner(string? UserModelId, string? Executable);

/// <summary>
/// Diz de qual aplicativo é cada janela. As regras vieram de observar os programas mais comuns em um
/// Windows 11: nem sempre a janela pertence ao mesmo .exe que o atalho abre.
/// </summary>
public sealed class AppMatcher(IEnumerable<AppIdentity> startMenu, string windowsFolder)
{
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

    /// <summary>Sites instalados como aplicativo pelo Chrome e pelo Edge: a janela é do navegador, mas não é ele.</summary>
    private const string WebAppMark = "._crx_";

    /// <summary>Onde lojas de jogos guardam os jogos, dentro da própria pasta. Um jogo não é a loja.</summary>
    private static readonly string[] GameFolders = [@"\steamapps\", @"\games\"];

    /// <summary>Programas do Windows que são vários aplicativos: o que muda é o argumento do atalho.</summary>
    private static readonly string[] SharedPrograms = ["mmc.exe", "explorer.exe"];

    /// <summary>Quantos atalhos abrem cada programa.</summary>
    private readonly Dictionary<string, int> _programs = startMenu
        .Select(app => app.Executable).OfType<string>()
        .GroupBy(program => program, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Posição da janela mais recente do aplicativo, ou nulo se ele não tiver nenhuma.</summary>
    /// <param name="windows">Da que está mais na frente para a mais atrás.</param>
    public int? Find(AppIdentity app, IReadOnlyList<WindowOwner> windows) =>
        FindFirst(windows, window => IsSame(app, window)) ?? FindFirst(windows, window => IsFromSameInstallation(app, window));

    private bool IsSame(AppIdentity app, WindowOwner window)
    {
        if (window.UserModelId is not null && window.UserModelId.Equals(app.UserModelId, IgnoreCase)) return true;
        if (app.Executable is null || !app.Executable.Equals(window.Executable, IgnoreCase)) return false;
        if (window.UserModelId?.Contains(WebAppMark, IgnoreCase) == true) return false;
        return !(app.HasArguments && IsShared(app.Executable));
    }

    /// <summary>
    /// O atalho abre um programa e a janela é de outro, instalado junto: o Discord roda de uma subpasta
    /// que muda a cada atualização, e a janela da Steam é de um programa auxiliar.
    /// </summary>
    private bool IsFromSameInstallation(AppIdentity app, WindowOwner window)
    {
        if (app is not { UserModelId: not null, Executable: { } program } || IsPartOfWindows(program)) return false;
        if (window is not { UserModelId: null, Executable: { } owner }) return false;

        var folder = program[..(program.LastIndexOf('\\') + 1)];
        return folder.Length > 0
            && owner.StartsWith(folder, IgnoreCase)
            && !_programs.ContainsKey(owner)
            && !GameFolders.Any(games => owner.AsSpan(folder.Length - 1).Contains(games, IgnoreCase));
    }

    private bool IsShared(string program) =>
        _programs.GetValueOrDefault(program) > 1 || SharedPrograms.Any(shared => program.EndsWith('\\' + shared, IgnoreCase));

    private bool IsPartOfWindows(string program) => program.StartsWith(windowsFolder + '\\', IgnoreCase);

    private static int? FindFirst(IReadOnlyList<WindowOwner> windows, Func<WindowOwner, bool> matches)
    {
        for (var i = 0; i < windows.Count; i++)
        {
            if (matches(windows[i])) return i;
        }
        return null;
    }
}
