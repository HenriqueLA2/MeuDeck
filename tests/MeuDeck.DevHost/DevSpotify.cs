using System.Buffers.Binary;
using System.IO.Compression;
using MeuDeck.Core.Config;
using MeuDeck.Core.Spotify;

namespace MeuDeck.DevHost;

/// <summary>Um Spotify de mentira, com três músicas e capas desenhadas na hora.</summary>
internal sealed class DevSpotify : ISpotifyPlayer
{
    private static readonly (string Title, string Artist, CoverImage Cover)[] Songs =
    [
        ("Águas de março", "Elis Regina e Tom Jobim", DrawCover(0x1B4965, 0xF4A259)),
        ("Uma música de nome bem comprido, só para testar", "Artista Um, Artista Dois, Artista Três", DrawCover(0x7B2D8B, 0xFF8FA3)),
        ("Sol", "Banda", DrawCover(0xFFE66D, 0xF25F5C)),
    ];

    private int _song;

    public SpotifyState State { get; private set; } = SpotifyState.Closed;

    public string Details => "de desenvolvimento";

    public event Action? StateChanged;

    public void Open() => Show(isPlaying: true);

    public void Close()
    {
        State = SpotifyState.Closed;
        StateChanged?.Invoke();
    }

    public Task<bool> SendAsync(SpotifyCommand command, CancellationToken cancellation)
    {
        if (command != SpotifyCommand.PlayPause)
            _song = (_song + (command == SpotifyCommand.Next ? 1 : Songs.Length - 1)) % Songs.Length;
        Show(command != SpotifyCommand.PlayPause || !State.IsPlaying);
        return Task.FromResult(true);
    }

    private void Show(bool isPlaying)
    {
        var (title, artist, cover) = Songs[_song];
        State = new SpotifyState(true, isPlaying, true, true, title, artist, cover);
        StateChanged?.Invoke();
    }

    /// <summary>Desenha dois círculos sobre um fundo e grava em PNG.</summary>
    private static CoverImage DrawCover(int background, int foreground)
    {
        const int size = 200;
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < size; y++)
            {
                zlib.WriteByte(0);
                for (var x = 0; x < size; x++)
                {
                    var inside = Math.Pow(x - 60, 2) + Math.Pow(y - 80, 2) < 4900 ^ Math.Pow(x - 130, 2) + Math.Pow(y - 120, 2) < 3600;
                    var color = inside ? foreground : background;
                    zlib.Write([(byte)(color >> 16), (byte)(color >> 8), (byte)color]);
                }
            }
        }
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        (header[8], header[9]) = (8, 2);
        return CoverImage.TryCreate([
            0x89, .. "PNG\r\n\u001a\n"u8, .. Chunk("IHDR"u8, header), .. Chunk("IDAT"u8, raw.ToArray()), .. Chunk("IEND"u8, []),
        ])!;
    }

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
