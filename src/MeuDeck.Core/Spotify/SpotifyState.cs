using System.Security.Cryptography;

namespace MeuDeck.Core.Spotify;

/// <summary>O que o Spotify está fazendo agora.</summary>
/// <param name="IsOpen">O app está aberto e já tocou algo; antes disso o Windows não o enxerga.</param>
public sealed record SpotifyState(
    bool IsOpen, bool IsPlaying, bool CanGoNext, bool CanGoBack, string Title, string Artist, CoverImage? Cover)
{
    public static SpotifyState Closed { get; } = new(false, false, false, false, "", "", null);
}

/// <summary>Capa do álbum. Duas capas são iguais quando o conteúdo é igual.</summary>
public sealed class CoverImage : IEquatable<CoverImage>
{
    private CoverImage(byte[] content, string contentType)
    {
        (Content, ContentType) = (content, contentType);
        Id = Convert.ToHexStringLower(SHA256.HashData(content))[..16];
    }

    /// <summary>Impressão digital do conteúdo. No endereço da imagem, permite guardá-la sem medo de ficar velha.</summary>
    public string Id { get; }

    public byte[] Content { get; }

    public string ContentType { get; }

    /// <summary>Reconhece o formato pelos primeiros bytes, sem confiar no que o player declara.</summary>
    public static CoverImage? TryCreate(byte[] content) =>
        content.AsSpan() switch
        {
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => new CoverImage(content, "image/png"),
            [0xFF, 0xD8, 0xFF, ..] => new CoverImage(content, "image/jpeg"),
            _ => null,
        };

    public bool Equals(CoverImage? other) => other?.Id == Id;

    public override bool Equals(object? obj) => Equals(obj as CoverImage);

    public override int GetHashCode() => Id.GetHashCode();
}
