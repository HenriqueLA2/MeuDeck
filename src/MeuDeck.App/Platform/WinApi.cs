using System.Runtime.InteropServices;
using Windows.Win32.Foundation;

namespace MeuDeck.App.Platform;

/// <summary>Cuidados comuns ao usar as APIs do Windows feitas em COM.</summary>
internal static class WinApi
{
    /// <summary>
    /// O .NET traduz alguns erros do COM para tipos próprios, como "acesso negado". Quem usa essas APIs
    /// deve tratar todos como "o Windows não respondeu".
    /// </summary>
    public static bool IsFailure(Exception exception) =>
        exception is COMException or UnauthorizedAccessException or NotImplementedException or InvalidCastException
            or TypeInitializationException;

    /// <summary>Para o que pode falhar sem prejuízo, como deixar de ouvir um app que já fechou.</summary>
    public static bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            return false;
        }
    }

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
