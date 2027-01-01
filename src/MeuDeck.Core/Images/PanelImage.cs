using System.Security.Cryptography;

namespace MeuDeck.Core.Images;

/// <summary>Imagem que o PC manda para o painel. Duas são iguais quando o conteúdo é igual.</summary>
public sealed class PanelImage : IEquatable<PanelImage>
{
    private PanelImage(byte[] content, string contentType)
    {
        (Content, ContentType) = (content, contentType);
        Id = Convert.ToHexStringLower(SHA256.HashData(content))[..16];
    }

    /// <summary>Impressão digital do conteúdo. No endereço da imagem, permite guardá-la sem medo de ficar velha.</summary>
    public string Id { get; }

    /// <summary>Endereço da imagem no servidor do painel.</summary>
    public string Path => $"/api/images/{Id}";

    public byte[] Content { get; }

    public string ContentType { get; }

    /// <summary>Reconhece o formato pelos primeiros bytes, sem confiar no que a origem declara.</summary>
    public static PanelImage? TryCreate(byte[] content) =>
        content.AsSpan() switch
        {
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => new PanelImage(content, "image/png"),
            [0xFF, 0xD8, 0xFF, ..] => new PanelImage(content, "image/jpeg"),
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] =>
                new PanelImage(content, "image/webp"),
            _ => null,
        };

    public bool Equals(PanelImage? other) => other?.Id == Id;

    public override bool Equals(object? obj) => Equals(obj as PanelImage);

    public override int GetHashCode() => Id.GetHashCode();
}
