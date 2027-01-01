namespace MeuDeck.Core.Actions;

/// <summary>
/// Como um botão deve aparecer neste momento. O que ficar nulo mantém a aparência cadastrada pela
/// pessoa.
/// </summary>
public sealed record ButtonState
{
    public string? Name { get; init; }

    public string? Icon { get; init; }

    public string? Color { get; init; }

    /// <summary>Endereço de uma imagem, neste mesmo servidor, para cobrir a tecla.</summary>
    public string? Image { get; init; }

    /// <summary>Endereço de uma imagem, neste mesmo servidor, para usar no lugar do ícone.</summary>
    public string? IconImage { get; init; }

    /// <summary>Diz se está no ar: a cena, a live ou a gravação do botão. Nulo se não se aplica.</summary>
    public bool? Active { get; init; }

    /// <summary>Diz se está ligado: o aplicativo aberto, o modo escolhido, o microfone com som. Nulo se não se aplica.</summary>
    public bool? Open { get; init; }

    /// <summary>Verdadeiro enquanto o PC trabalha no que a tecla pediu, como abrir um programa.</summary>
    public bool? Busy { get; init; }

    /// <summary>
    /// Há quantos milissegundos está em andamento. O celular continua a contagem sozinho e a mostra no lugar do nome.
    /// </summary>
    public long? Elapsed { get; init; }

    /// <summary>Falso deixa a tecla em repouso: ela responde, mas explica por que não pode agir.</summary>
    public bool Available { get; init; } = true;
}
