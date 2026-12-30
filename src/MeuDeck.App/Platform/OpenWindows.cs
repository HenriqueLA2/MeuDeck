using System.Runtime.InteropServices;
using MeuDeck.Core.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Threading;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.PropertiesSystem;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MeuDeck.App.Platform;

internal readonly record struct OpenWindow(HWND Handle, WindowOwner Owner);

/// <summary>As janelas que aparecem no Alt+Tab, da que está mais na frente para a mais atrás.</summary>
internal static class OpenWindows
{
    private const string ExplorerClass = "CabinetWClass";
    private const string ExplorerId = "Microsoft.Windows.Explorer";

    public static List<OpenWindow> Read()
    {
        List<HWND> handles = [];
        PInvoke.EnumWindows((window, _) =>
        {
            if (IsListed(window)) handles.Add(window);
            return true;
        }, 0);

        List<OpenWindow> windows = [];
        var processes = new Dictionary<uint, WindowOwner>(); // um programa costuma ter várias janelas
        foreach (var window in handles)
        {
            var id = IdOf(window);
            // Sem título costuma ser uma tela de abertura. A exceção é o Edge na primeira vez, que informa o código.
            if (id is null && PInvoke.GetWindowTextLength(window) == 0) continue;
            windows.Add(new OpenWindow(window, OwnerOf(window, id, processes)));
        }
        return windows;
    }

    private static bool IsListed(HWND window)
    {
        if (!PInvoke.IsWindowVisible(window)) return false;
        if (!PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_OWNER).IsNull) return false;
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        var isTool = style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_APPWINDOW);
        return !isTool && !IsHiddenBySystem(window);
    }

    /// <summary>
    /// Aplicativos da Microsoft Store deixam janelas prontas e escondidas depois de fechados. As de outra
    /// área de trabalho também estão escondidas, mas continuam abertas de verdade.
    /// </summary>
    private static unsafe bool IsHiddenBySystem(HWND window)
    {
        uint reason = 0;
        var hidden = PInvoke.DwmGetWindowAttribute(
            window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, MemoryMarshal.AsBytes(new Span<uint>(ref reason))).Succeeded && reason != 0;
        return hidden && !IsOnAnotherDesktop(window);
    }

    private static unsafe bool IsOnAnotherDesktop(HWND window)
    {
        try
        {
            var manager = (IVirtualDesktopManager)new VirtualDesktopManager();
            BOOL isHere;
            manager.IsWindowOnCurrentVirtualDesktop(window, &isHere);
            Guid desktop;
            manager.GetWindowDesktopId(window, &desktop);
            return !isHere && desktop != Guid.Empty;
        }
        catch (Exception ex) when (WinApi.IsFailure(ex))
        {
            return false;
        }
    }

    private static WindowOwner OwnerOf(HWND window, string? windowId, Dictionary<uint, WindowOwner> processes)
    {
        PInvoke.GetWindowThreadProcessId(window, out var id);
        if (!processes.TryGetValue(id, out var process)) processes[id] = process = DescribeProcess(id);
        if (windowId is not null) return process with { UserModelId = windowId };
        return process.UserModelId is null && ClassOf(window) == ExplorerClass ? process with { UserModelId = ExplorerId } : process;
    }

    private static WindowOwner DescribeProcess(uint id)
    {
        using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsInvalid) return new WindowOwner(null, null);

        Span<char> buffer = stackalloc char[1024];
        var length = (uint)buffer.Length;
        var path = PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, ref length)
            ? buffer[..(int)length].ToString()
            : null;
        length = (uint)buffer.Length;
        var package = PInvoke.GetApplicationUserModelId(process, ref length, buffer) == WIN32_ERROR.ERROR_SUCCESS
            ? buffer[..((int)length - 1)].ToString() // o tamanho inclui o fim do texto
            : null;
        return new WindowOwner(package, path);
    }

    /// <summary>Código que a própria janela informa, o mesmo que a barra de tarefas usa para agrupar.</summary>
    private static unsafe string? IdOf(HWND window)
    {
        var wanted = typeof(IPropertyStore).GUID;
        if (PInvoke.SHGetPropertyStoreForWindow(window, &wanted, out var store).Failed) return null;
        try
        {
            var key = PInvoke.PKEY_AppUserModel_ID;
            ((IPropertyStore)store).GetValue(&key, out var value);
            var id = value.Anonymous.Anonymous.vt == VARENUM.VT_LPWSTR ? value.Anonymous.Anonymous.Anonymous.pwszVal.ToString() : null;
            PInvoke.PropVariantClear(ref value);
            return string.IsNullOrEmpty(id) ? null : id;
        }
        catch (Exception ex) when (WinApi.IsFailure(ex))
        {
            return null; // a janela fechou neste instante
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static string ClassOf(HWND window)
    {
        Span<char> buffer = stackalloc char[256];
        return buffer[..PInvoke.GetClassName(window, buffer)].ToString();
    }
}
