namespace MeuDeck.Core.Actions;

/// <summary>
/// Como um botão deve aparecer neste momento. O que ficar nulo mantém a aparência cadastrada pela
/// pessoa.
/// </summary>
public sealed record ButtonState
{
    public string? Name { get; init; }

    public string? Icon { get; init; }

    /// <summary>Endereço de uma imagem, neste mesmo servidor, para cobrir a tecla.</summary>
    public string? Image { get; init; }

    /// <summary>Endereço de uma imagem, neste mesmo servidor, para usar no lugar do ícone.</summary>
    public string? IconImage { get; init; }

    /// <summary>Em um grupo de opções, como as cenas do OBS, diz se esta é a atual. Nulo se não se aplica.</summary>
    public bool? Active { get; init; }

    /// <summary>Diz se o aplicativo do botão está aberto. Nulo se não se aplica.</summary>
    public bool? Open { get; init; }

    /// <summary>Falso deixa a tecla em repouso: ela responde, mas explica por que não pode agir.</summary>
    public bool Available { get; init; } = true;
}
