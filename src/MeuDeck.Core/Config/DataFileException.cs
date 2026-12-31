namespace MeuDeck.Core.Config;

/// <summary>
/// Um arquivo do MeuDeck existe e está bom, mas não pode ser usado agora. Abrir mesmo assim começaria um painel
/// novo por cima do que a pessoa montou, então o app não abre e explica. A mensagem é para ela.
/// </summary>
/// <param name="canRetry">Falso quando esperar não resolve: o arquivo é de uma versão mais nova.</param>
public sealed class DataFileException(string message, bool canRetry, Exception? inner = null) : Exception(message, inner)
{
    public bool CanRetry => canRetry;
}
