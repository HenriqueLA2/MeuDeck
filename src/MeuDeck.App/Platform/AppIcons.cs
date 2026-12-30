using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using MeuDeck.Core.Images;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Shell;

namespace MeuDeck.App.Platform;

/// <summary>Lê o ícone que o Windows mostra para um aplicativo. Precisa de uma <see cref="StaThread"/>.</summary>
internal static class AppIcons
{
    /// <summary>Nítido em uma tecla de celular, sem pesar.</summary>
    private const int PanelSize = 192;

    public static PanelImage? ReadForPanel(string target)
    {
        using var icon = Read(target, PanelSize);
        if (icon is null) return null;
        using var output = new MemoryStream();
        icon.Save(output, ImageFormat.Png);
        return PanelImage.TryCreate(output.ToArray());
    }

    /// <summary>Nulo se o aplicativo não existir mais ou não tiver ícone.</summary>
    public static unsafe Bitmap? Read(string target, int size)
    {
        object item;
        var wanted = typeof(IShellItemImageFactory).GUID;
        fixed (char* name = target)
        {
            if (PInvoke.SHCreateItemFromParsingName(name, null!, &wanted, out item).Failed) return null;
        }
        var handle = default(HBITMAP);
        try
        {
            ((IShellItemImageFactory)item).GetImage(new SIZE(size, size), SIIGBF.SIIGBF_ICONONLY, &handle);
            return Convert(handle);
        }
        catch (Exception ex) when (WinApi.IsFailure(ex))
        {
            return null;
        }
        finally
        {
            if (!handle.IsNull) PInvoke.DeleteObject(handle);
        }
    }

    /// <summary>Copia preservando a transparência, que o .NET descarta ao converter um HBITMAP.</summary>
    private static unsafe Bitmap? Convert(HBITMAP handle)
    {
        BITMAP details;
        if (PInvoke.GetObject(handle, sizeof(BITMAP), &details) == 0) return null;
        var size = Math.Min(details.bmWidth, details.bmHeight);
        var pixels = new int[details.bmWidth * details.bmHeight];
        var format = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = details.bmWidth, biHeight = -details.bmHeight, biPlanes = 1, biBitCount = 32,
            },
        };
        var screen = PInvoke.GetDC(HWND.Null);
        try
        {
            fixed (int* first = pixels)
            {
                if (PInvoke.GetDIBits(screen, handle, 0, (uint)details.bmHeight, first, &format, DIB_USAGE.DIB_RGB_COLORS) == 0) return null;
            }
        }
        finally
        {
            PInvoke.ReleaseDC(HWND.Null, screen);
        }
        // Ícones muito antigos não têm transparência gravada: todos os pontos viriam invisíveis.
        if (Array.TrueForAll(pixels, pixel => (pixel >>> 24) == 0))
            for (var i = 0; i < pixels.Length; i++) pixels[i] |= unchecked((int)0xFF000000);

        if (details.bmWidth != details.bmHeight) return Copy(pixels, details.bmWidth, new Rectangle(0, 0, size, size));
        var area = IconTrimmer.Find(pixels, size);
        return Copy(pixels, details.bmWidth, new Rectangle(area.X, area.Y, area.Size, area.Size));
    }

    private static unsafe Bitmap Copy(int[] pixels, int width, Rectangle area)
    {
        // As cores vêm multiplicadas pela transparência, e o formato precisa dizer isso para as bordas não escurecerem.
        var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(Point.Empty, area.Size), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        for (var y = 0; y < area.Height; y++)
            pixels.AsSpan((area.Y + y) * width + area.X, area.Width).CopyTo(new Span<int>((byte*)data.Scan0 + y * data.Stride, area.Width));
        bitmap.UnlockBits(data);
        return bitmap;
    }
}
