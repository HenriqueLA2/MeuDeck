using System.Runtime.InteropServices;

namespace MeuDeck.App;

/// <summary>Cores de texto do Windows 11, legíveis nos temas claro e escuro.</summary>
internal static class Theme
{
    public static Color Success => Pick(light: 0x0F7B0F, dark: 0x6CCB5F);

    public static Color Caution => Pick(light: 0x9D5D00, dark: 0xFCE100);

    public static Color Link => Pick(light: 0x003E92, dark: 0x99EBFF);

    private static Color Pick(int light, int dark) =>
        Color.FromArgb(unchecked((int)0xFF000000) | (Application.IsDarkModeEnabled ? dark : light));
}

internal static class SafeClipboard
{
    /// <summary>Falso se outro programa estiver segurando a área de transferência.</summary>
    public static bool TryCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }
}
