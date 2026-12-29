using System.Runtime.InteropServices;
using Windows.Win32.Foundation;

namespace MeuDeck.App.Platform;

/// <summary>Troca textos com o COM sem vazar memória.</summary>
internal static class ComText
{
    /// <summary>Copia um texto devolvido pelo COM e libera a memória dele.</summary>
    public static string? Take(BSTR value)
    {
        try
        {
            return value.ToString();
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }

    /// <summary>Entrega um texto ao COM, que faz a própria cópia, e libera o original.</summary>
    public static void Give(string text, Action<BSTR> receive)
    {
        var value = Marshal.StringToBSTR(text);
        try
        {
            receive((BSTR)value);
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }
}
