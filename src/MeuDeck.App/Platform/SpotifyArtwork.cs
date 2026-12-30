using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MeuDeck.Core.Images;
using MeuDeck.Core.Spotify;
using Windows.Storage.Streams;

namespace MeuDeck.App.Platform;

/// <summary>Lê a capa oferecida pelo Windows e tira a moldura com o logotipo do Spotify.</summary>
internal sealed class SpotifyArtwork
{
    private const ulong MaxBytes = 4 * 1024 * 1024;

    // A mesma capa chega várias vezes seguidas; só a primeira precisa ser recortada.
    private PanelImage? _original;
    private PanelImage? _cropped;

    /// <summary>Nulo se a imagem vier vazia ou pela metade. Nunca a da música anterior.</summary>
    public async Task<PanelImage?> ReadAsync(IRandomAccessStreamReference thumbnail)
    {
        try
        {
            using var stream = await thumbnail.OpenReadAsync();
            if (stream.Size is 0 or > MaxBytes) return null;
            var content = new byte[stream.Size];
            await stream.AsStreamForRead().ReadExactlyAsync(content);

            if (PanelImage.TryCreate(content) is not { } original) return null;
            if (!original.Equals(_original)) (_original, _cropped) = (original, Crop(original));
            return _cropped;
        }
        catch (Exception ex) when (WinApi.IsFailure(ex) || ex is IOException or ArgumentException or ExternalException)
        {
            return null;
        }
    }

    private static PanelImage Crop(PanelImage original)
    {
        using var source = new Bitmap(new MemoryStream(original.Content));
        if (ArtworkFinder.Find(ReadPixels(source), source.Width, source.Height) is not { } area) return original;

        using var artwork = source.Clone(new Rectangle(area.X, area.Y, area.Size, area.Size), PixelFormat.Format32bppArgb);
        using var output = new MemoryStream();
        artwork.Save(output, ImageFormat.Png);
        return PanelImage.TryCreate(output.ToArray()) ?? original;
    }

    private static int[] ReadPixels(Bitmap image)
    {
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new int[image.Width * image.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            image.UnlockBits(data);
        }
    }
}
