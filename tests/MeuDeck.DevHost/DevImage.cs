using System.Buffers.Binary;
using System.IO.Compression;
using MeuDeck.Core.Images;

namespace MeuDeck.DevHost;

/// <summary>Desenha imagens de teste em PNG, sem depender de bibliotecas gráficas.</summary>
internal static class DevImage
{
    /// <param name="colorAt">Cor de cada ponto, em ARGB.</param>
    public static PanelImage Draw(int size, Func<int, int, uint> colorAt)
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < size; y++)
            {
                zlib.WriteByte(0);
                for (var x = 0; x < size; x++)
                {
                    var color = colorAt(x, y);
                    zlib.Write([(byte)(color >> 16), (byte)(color >> 8), (byte)color, (byte)(color >> 24)]);
                }
            }
        }
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        (header[8], header[9]) = (8, 6);
        return PanelImage.TryCreate([
            0x89, .. "PNG\r\n\u001a\n"u8, .. Chunk("IHDR"u8, header), .. Chunk("IDAT"u8, raw.ToArray()), .. Chunk("IEND"u8, []),
        ])!;
    }

    public static bool IsInside(int x, int y, int radius) => x * x + y * y < radius * radius;

    private static byte[] Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        byte[] body = [.. type, .. data];
        var crc = uint.MaxValue;
        foreach (var value in body)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        var chunk = new byte[body.Length + 8];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        body.CopyTo(chunk, 4);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(body.Length + 4), ~crc);
        return chunk;
    }
}
