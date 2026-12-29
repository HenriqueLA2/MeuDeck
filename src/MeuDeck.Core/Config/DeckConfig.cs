using System.Text.Json.Serialization;

namespace MeuDeck.Core.Config;

/// <summary>Conteúdo do config.json: as páginas e os botões do painel.</summary>
public sealed record DeckConfig(int Version, IReadOnlyList<DeckPage> Pages)
{
    /// <summary>Aumenta quando o app ganha botões prontos ou muda o formato; ver <see cref="ConfigUpgrade"/>.</summary>
    public const int CurrentVersion = 2;

    public DeckButton? FindButton(string id) =>
        Pages.SelectMany(page => page.Buttons).FirstOrDefault(button => button.Id == id);

    public static DeckConfig CreateDefault() =>
        new(CurrentVersion, [new DeckPage("main", "Principal", [.. DefaultButtons.Spotify, DefaultButtons.Test])]);
}

public sealed record DeckPage(string Id, string Name, IReadOnlyList<DeckButton> Buttons);

public sealed record DeckButton(string Id, string Name, string Icon, string Color, DeckAction Action);

/// <summary>
/// O que um botão faz no PC. Cada tipo de ação é uma classe própria, então o JSON só
/// consegue descrever ações que o app conhece: não existe um tipo "comando livre".
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TestAction), "test")]
[JsonDerivedType(typeof(SpotifyAction), "spotify")]
public abstract record DeckAction;

/// <summary>Mostra uma notificação no PC, para conferir se a conexão funciona.</summary>
public sealed record TestAction : DeckAction;

/// <summary>Controla o aplicativo do Spotify, e nenhum outro.</summary>
public sealed record SpotifyAction(SpotifyCommand Command) : DeckAction;

public enum SpotifyCommand
{
    PlayPause,
    Next,
    Previous,
}
