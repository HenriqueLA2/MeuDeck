using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MeuDeck.Core.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace MeuDeck.App.Platform;

/// <param name="Target">O que abrir: um item do Menu Iniciar ou o caminho de um programa.</param>
internal sealed record InstalledApp(string Name, string Target, AppIdentity Identity);

/// <summary>Lista os aplicativos do Menu Iniciar, inclusive os da Microsoft Store. Precisa de uma <see cref="StaThread"/>.</summary>
internal static class StartMenu
{
    private const string TargetPrefix = @"shell:AppsFolder\";

    private static readonly string[] ProgramExtensions = [".exe", ".msc", ".appref-ms"];

    public static unsafe IReadOnlyList<InstalledApp> Read()
    {
        var (appsFolder, shellItem) = (PInvoke.FOLDERID_AppsFolder, typeof(IShellItem).GUID);
        PInvoke.SHGetKnownFolderItem(&appsFolder, KNOWN_FOLDER_FLAG.KF_FLAG_DEFAULT, HANDLE.Null, &shellItem, out var folder).ThrowOnFailure();
        var (enumerate, wanted) = (PInvoke.BHID_EnumItems, typeof(IEnumShellItems).GUID);
        ((IShellItem)folder).BindToHandler(null!, &enumerate, &wanted, out var pointer);
        var items = (IEnumShellItems)Marshal.GetObjectForIUnknown((nint)pointer);
        Marshal.Release((nint)pointer);

        List<InstalledApp> apps = [];
        var buffer = new IShellItem[1];
        while (true)
        {
            uint count = 0;
            items.Next(1, buffer, &count);
            if (count == 0) break;
            if (Describe((IShellItem2)buffer[0]) is { } app) apps.Add(app);
        }
        return apps;
    }

    /// <summary>Um programa fora do Menu Iniciar, escolhido pela pessoa.</summary>
    public static InstalledApp FromFile(string path) =>
        new(Path.GetFileNameWithoutExtension(path), path, new AppIdentity(null, path));

    /// <summary>Nulo para o que não é aplicativo: manuais, sites e desinstaladores também moram no Menu Iniciar.</summary>
    private static InstalledApp? Describe(IShellItem2 item)
    {
        var id = NameOf(item, SIGDN.SIGDN_PARENTRELATIVEPARSING);
        var name = NameOf(item, SIGDN.SIGDN_NORMALDISPLAY);
        if (id is null || name is null) return null;

        var target = TextOf(item, PInvoke.PKEY_Link_TargetParsingPath);
        if (!IsProgram(target) || IsUninstaller(name, target)) return null;
        var executable = target?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true && Path.IsPathFullyQualified(target)
            ? target
            : null;
        return new InstalledApp(
            name, TargetPrefix + id,
            new AppIdentity(id, executable, HasArguments: !string.IsNullOrWhiteSpace(TextOf(item, PInvoke.PKEY_Link_Arguments))));
    }

    private static bool IsProgram(string? target)
    {
        if (string.IsNullOrEmpty(target)) return true; // aplicativos da Microsoft Store não têm atalho
        if (target.StartsWith("::", StringComparison.Ordinal)) return true; // partes do Windows, como o Explorador
        // Jogos usam endereços próprios, como steam://. Os http:// são só sites.
        if (target.Contains("://")) return !target.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        return ProgramExtensions.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsUninstaller(string name, string? target) =>
        name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Desinstalar", StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(target)?.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) == true;

    private static unsafe string? NameOf(IShellItem2 item, SIGDN kind)
    {
        PWSTR name;
        item.GetDisplayName(kind, &name);
        return Take(name);
    }

    private static unsafe string? TextOf(IShellItem2 item, PROPERTYKEY key)
    {
        try
        {
            PWSTR text;
            item.GetString(&key, &text);
            return Take(text);
        }
        catch (COMException)
        {
            return null; // o item não tem essa informação
        }
    }

    private static unsafe string? Take(PWSTR text)
    {
        var value = text.ToString();
        Marshal.FreeCoTaskMem((nint)text.Value);
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
