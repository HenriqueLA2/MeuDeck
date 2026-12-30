using System.Security;
using Microsoft.Win32;

namespace MeuDeck.App.Platform;

/// <summary>
/// Abrir junto com o Windows, só para a conta atual e sem pedir administrador. A pessoa também pode desligar
/// isto em Configurações, Aplicativos, Inicialização, e o que ela decidir lá vale aqui.
/// </summary>
internal static class WindowsStartup
{
    /// <summary>Com isto na linha de comando, o app abre direto na bandeja.</summary>
    public const string Argument = "--startup";

    private const string Name = "MeuDeck";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>Onde o Windows anota o que a pessoa ligou ou desligou nas Configurações.</summary>
    private const string ChoiceKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static string Command => $"\"{Environment.ProcessPath}\" {Argument}";

    public static bool IsEnabled
    {
        get
        {
            if (Read(RunKey) is not string) return false;
            // Sem anotação, ou com o primeiro byte par, o Windows abre o app. Ímpar quer dizer desligado lá.
            return Read(ChoiceKey) is not byte[] { Length: > 0 } choice || choice[0] % 2 == 0;
        }
    }

    /// <summary>Devolve falso se o Windows não deixar, como em um PC administrado por uma empresa.</summary>
    public static bool TrySet(bool enabled)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            using var choice = Registry.CurrentUser.CreateSubKey(ChoiceKey);
            if (enabled) run.SetValue(Name, Command);
            else run.DeleteValue(Name, throwOnMissingValue: false);
            choice.DeleteValue(Name, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Se este .exe não é o que o Windows abre, porque mudou de pasta ou é outra versão, passa a ser. Quem
    /// desligou a opção continua com ela desligada.
    /// </summary>
    public static void FollowThisFile()
    {
        if (Read(RunKey) is not string command || command == Command) return;
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            run.SetValue(Name, Command);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            // Continua valendo o que estava lá.
        }
    }

    private static object? Read(string key)
    {
        try
        {
            using var opened = Registry.CurrentUser.OpenSubKey(key);
            return opened?.GetValue(Name);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return null;
        }
    }
}
