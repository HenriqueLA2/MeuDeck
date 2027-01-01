using System.Text.Json.Serialization;

namespace MeuDeck.Core.Editing;

/// <summary>
/// Uma mudança no painel pedida pelo celular. A ação de uma tecla vai sempre como um código da lista
/// oferecida pelo PC; não há como descrever aqui o que ela faz.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(CreateButton), "createButton")]
[JsonDerivedType(typeof(ChangeButton), "changeButton")]
[JsonDerivedType(typeof(MoveButtons), "moveButtons")]
[JsonDerivedType(typeof(DeleteButton), "deleteButton")]
[JsonDerivedType(typeof(CreatePage), "createPage")]
[JsonDerivedType(typeof(RenamePage), "renamePage")]
[JsonDerivedType(typeof(MovePage), "movePage")]
[JsonDerivedType(typeof(DeletePage), "deletePage")]
[JsonDerivedType(typeof(Restore), "restore")]
[JsonDerivedType(typeof(SetTheme), "setTheme")]
[JsonDerivedType(typeof(SetCustomTheme), "setCustomTheme")]
public abstract record DeckEdit;

/// <summary>Cria uma tecla no fim da página.</summary>
public sealed record CreateButton(string Page, string Name, string Icon, string Color, string Action) : DeckEdit;

/// <param name="Action">Nulo mantém a ação atual, que pode não constar na lista: uma cena, com o OBS fechado.</param>
public sealed record ChangeButton(string Id, string Name, string Icon, string Color, string? Action = null) : DeckEdit;

/// <param name="Before">Tecla que ficará logo depois delas. Nulo leva para o fim da página.</param>
public sealed record MoveButtons(IReadOnlyList<string> Ids, string Page, string? Before = null) : DeckEdit;

public sealed record DeleteButton(string Id) : DeckEdit;

public sealed record CreatePage(string Name) : DeckEdit;

public sealed record RenamePage(string Id, string Name) : DeckEdit;

/// <param name="Before">Página que ficará logo depois dela. Nulo leva para o fim.</param>
public sealed record MovePage(string Id, string? Before = null) : DeckEdit;

/// <summary>Exclui a página com as teclas dela.</summary>
public sealed record DeletePage(string Id) : DeckEdit;

/// <summary>Traz de volta uma tecla ou página excluída há pouco.</summary>
public sealed record Restore(string Id) : DeckEdit;

/// <summary>Muda a aparência do painel em todos os celulares para um dos temas prontos.</summary>
public sealed record SetTheme(string Theme) : DeckEdit;

/// <summary>Usa o tema que a pessoa montou.</summary>
/// <param name="Photo">Identificador de uma foto que o PC já recebeu. Nulo deixa só a cor.</param>
public sealed record SetCustomTheme(string Color, string Shape, string? Photo = null) : DeckEdit;
