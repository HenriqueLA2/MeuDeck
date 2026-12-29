using System.Text.Json.Serialization;

namespace MeuDeck.Core.Config;

/// <summary>Conteúdo do config.json: as páginas e os botões do painel.</summary>
/// <param name="KnownScenes">Cenas do OBS que já ganharam um botão, mesmo que ele tenha sido excluído depois.</param>
public sealed record DeckConfig(int Version, IReadOnlyList<DeckPage> Pages, IReadOnlyList<string>? KnownScenes = null)
{
    /// <summary>Aumenta quando o app ganha botões prontos ou muda o formato; ver <see cref="ConfigUpgrade"/>.</summary>
    public const int CurrentVersion = 3;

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
[JsonDerivedType(typeof(ObsSceneAction), "obsScene")]
public abstract record DeckAction;

/// <summary>Mostra uma notificação no PC, para conferir se a conexão funciona.</summary>
public sealed record TestAction : DeckAction;

/// <summary>Controla o aplicativo do Spotify, e nenhum outro.</summary>
public sealed record SpotifyAction(SpotifyCommand Command) : DeckAction;

/// <summary>Coloca uma cena do OBS no ar.</summary>
/// <param name="SceneId">Identificador da cena, quando a versão do OBS informa.</param>
public sealed record ObsSceneAction(string Scene, string? SceneId = null) : DeckAction;

public enum SpotifyCommand
{
    PlayPause,
    Next,
    Previous,
}
