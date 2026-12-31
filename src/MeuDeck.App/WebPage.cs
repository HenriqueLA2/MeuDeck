using System.ComponentModel;
using System.Diagnostics;

namespace MeuDeck.App;

internal static class WebPage
{
    /// <summary>Abre no navegador da pessoa. Quem chama só passa endereços do próprio projeto.</summary>
    public static void Open(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            MessageBox.Show($"O Windows não abriu o navegador. O endereço é:\n\n{address}", "MeuDeck", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
