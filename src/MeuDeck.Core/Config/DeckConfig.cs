using System.Text.Json.Serialization;

namespace MeuDeck.Core.Config;

/// <summary>Conteúdo do config.json: as páginas e os botões do painel.</summary>
public sealed record DeckConfig(int Version, IReadOnlyList<DeckPage> Pages)
{
    public const int CurrentVersion = 1;

    public DeckButton? FindButton(string id) =>
        Pages.SelectMany(page => page.Buttons).FirstOrDefault(button => button.Id == id);

    public static DeckConfig CreateDefault() => new(CurrentVersion,
    [
        new DeckPage("main", "Principal",
        [
            new DeckButton("test-connection", "Testar conexão", "signal", "#2f6bff", new TestAction()),
        ]),
    ]);
}

public sealed record DeckPage(string Id, string Name, IReadOnlyList<DeckButton> Buttons);

public sealed record DeckButton(string Id, string Name, string Icon, string Color, DeckAction Action);

/// <summary>
/// O que um botão faz no PC. Cada tipo de ação é uma classe própria, então o JSON só
/// consegue descrever ações que o app conhece: não existe um tipo "comando livre".
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TestAction), "test")]
public abstract record DeckAction;

/// <summary>Mostra uma notificação no PC, para conferir se a conexão funciona.</summary>
public sealed record TestAction : DeckAction;
