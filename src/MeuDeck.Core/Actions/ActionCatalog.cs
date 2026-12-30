using MeuDeck.Core.Config;

namespace MeuDeck.Core.Actions;

/// <summary>As ações de um tipo que a pessoa pode pôr em uma tecla agora.</summary>
/// <param name="Note">Por que falta alguma ação, ou como ter mais.</param>
public sealed record ActionGroup(string Name, IReadOnlyList<ActionOffer> Offers, string? Note = null);

/// <summary>
/// Tudo o que o celular pode escolher para uma tecla. Ele recebe nomes e códigos e devolve um código: o
/// que não estiver aqui não entra em tecla nenhuma.
/// </summary>
public sealed class ActionCatalog(IReadOnlyList<IActionHandler> handlers)
{
    public IReadOnlyList<ActionGroup> Groups => [.. handlers.Select(handler => handler.Offers)];

    public ActionOffer? Find(string key) =>
        Groups.SelectMany(group => group.Offers).FirstOrDefault(offer => offer.Key == key);

    /// <summary>A ação de uma tecla que já existe, mesmo que ela não possa ser escolhida agora.</summary>
    public ActionOffer? Describe(DeckAction action) =>
        handlers.FirstOrDefault(handler => handler.CanHandle(action))?.Describe(action);

    /// <summary>Nome do grupo a que a ação pertence.</summary>
    public string? GroupOf(DeckAction action) =>
        handlers.FirstOrDefault(handler => handler.CanHandle(action))?.Offers.Name;
}
