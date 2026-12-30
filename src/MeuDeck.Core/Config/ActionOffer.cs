namespace MeuDeck.Core.Config;

/// <summary>Uma ação pronta para virar tecla, com a aparência sugerida.</summary>
/// <param name="Key">Como o celular se refere a ela. O que a ação faz não sai do PC.</param>
/// <param name="Name">Nome sugerido para a tecla.</param>
public sealed record ActionOffer(string Key, DeckAction Action, string Name, string Icon, string Color)
{
    /// <summary>Como a ação aparece na lista, quando o nome da tecla não basta para explicá-la.</summary>
    public string Label { get; init; } = Name;

    /// <summary>O que convém saber ao usar esta ação.</summary>
    public string? Note { get; init; }

    /// <summary>Endereço do ícone do próprio aplicativo, quando a ação abre um.</summary>
    public string? IconImage { get; init; }

    public DeckButton CreateButton(string? id = null) =>
        new(id ?? Guid.NewGuid().ToString("N"), Name, Icon, Color, Action);
}
