using System.Runtime.CompilerServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MeuDeck.App.Platform;

/// <summary>Traz janelas para a frente a partir de um programa que está em segundo plano, o que o Windows dificulta.</summary>
internal static class Foreground
{
    private static readonly TimeSpan DirectTime = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan RestoreTime = TimeSpan.FromMilliseconds(900);

    public static HWND Current => PInvoke.GetForegroundWindow();

    /// <summary>
    /// O Windows só deixa mudar o foco quem recebeu ou enviou o último comando. Um movimento de mouse de
    /// zero pixels não muda nada na tela e põe o MeuDeck nessa posição, como faz o PowerToys, da Microsoft.
    /// </summary>
    public static void Claim() => PInvoke.SendInput([new INPUT { type = INPUT_TYPE.INPUT_MOUSE }], Unsafe.SizeOf<INPUT>());

    public static async Task<bool> BringAsync(HWND window)
    {
        if (IsInFront(window)) return true;
        if (PInvoke.IsIconic(window)) PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_RESTORE);
        Claim();
        // Se a janela estiver esperando uma resposta em uma caixa de diálogo, é a caixa que recebe o foco.
        PInvoke.SetForegroundWindow(PInvoke.GetLastActivePopup(window));
        if (await WaitAsync(() => IsInFront(window), DirectTime)) return true;

        // O Windows recusa o pedido quando um dos programas roda como administrador, como muita gente usa o
        // OBS. O caminho do Alt+Tab não tem essa limitação, desde que a janela esteja minimizada.
        if (!PInvoke.IsIconic(window))
        {
            PInvoke.PostMessage(window, PInvoke.WM_SYSCOMMAND, PInvoke.SC_MINIMIZE, 0);
            await WaitAsync(() => PInvoke.IsIconic(window), DirectTime);
        }
        PInvoke.SwitchToThisWindow(window, fUnknown: true);
        return await WaitAsync(() => IsInFront(window), RestoreTime);
    }

    private static bool IsInFront(HWND window)
    {
        // Uma janela pode receber o foco e continuar minimizada, sem ninguém ver.
        if (PInvoke.IsIconic(window)) return false;
        var current = Current;
        return current == window || PInvoke.GetAncestor(current, GET_ANCESTOR_FLAGS.GA_ROOTOWNER) == window;
    }

    private static async Task<bool> WaitAsync(Func<bool> condition, TimeSpan limit)
    {
        var deadline = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) return false;
            await Task.Delay(15);
        }
        return true;
    }
}
