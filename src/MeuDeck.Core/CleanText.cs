using System.Globalization;

namespace MeuDeck.Core;

/// <summary>Limpa os nomes que vêm do celular, que também aparecem no PC, nos avisos e no registro.</summary>
internal static class CleanText
{
    /// <summary>Une as partes de um emoji, como os das famílias. É o único invisível com motivo para estar em um nome.</summary>
    private const char EmojiJoiner = '\u200D';

    /// <summary>Uma linha só, sem os caracteres que não se veem ou que invertem a ordem do texto.</summary>
    /// <returns>Nulo se não sobrar nada.</returns>
    public static string? OneLine(string? text, int maxLength)
    {
        var clean = string.Concat((text ?? "").Where(IsVisible)).Trim();
        if (clean.Trim(EmojiJoiner).Length == 0) return null;
        if (clean.Length <= maxLength) return clean;
        // Cortar no meio de um emoji deixaria um caractere quebrado no fim.
        return clean[..(char.IsHighSurrogate(clean[maxLength - 1]) ? maxLength - 1 : maxLength)].TrimEnd();
    }

    private static bool IsVisible(char letter) =>
        letter == EmojiJoiner
        || char.GetUnicodeCategory(letter) is not (UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
}
