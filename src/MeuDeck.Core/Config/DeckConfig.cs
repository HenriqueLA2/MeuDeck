using System.Text.Json.Serialization;

namespace MeuDeck.Core.Config;

/// <summary>Conteúdo do config.json: as páginas e os botões do painel.</summary>
/// <param name="KnownScenes">Cenas do OBS que já ganharam um botão, mesmo que ele tenha sido excluído depois.</param>
public sealed record DeckConfig(int Version, IReadOnlyList<DeckPage> Pages, IReadOnlyList<string>? KnownScenes = null)
{
    /// <summary>Aumenta quando o app ganha botões prontos ou muda o formato; ver <see cref="ConfigUpgrade"/>.</summary>
    public const int CurrentVersion = 4;

    public DeckButton? FindButton(string id) =>
        Pages.SelectMany(page => page.Buttons).FirstOrDefault(button => button.Id == id);

    /// <summary>Acrescenta botões no fim da primeira página. O de teste fica por último enquanto estiver lá.</summary>
    public DeckConfig AddButtons(IReadOnlyList<DeckButton> added)
    {
        if (added.Count == 0) return this;
        if (Pages.Count == 0) return this with { Pages = [new DeckPage("main", "Principal", added)] };

        var first = Pages[0];
        var buttons = first.Buttons.ToList();
        buttons.InsertRange(buttons is [.., { Action: TestAction }] ? buttons.Count - 1 : buttons.Count, added);
        return this with { Pages = [first with { Buttons = buttons }, .. Pages.Skip(1)] };
    }

    /// <summary>Troca ou retira (nulo) botões de qualquer página. Sem mudança nenhuma, devolve a mesma configuração.</summary>
    public DeckConfig ChangeButtons(Func<DeckButton, DeckButton?> change)
    {
        var changed = false;
        List<DeckPage> pages = [.. Pages.Select(page => page with
        {
            Buttons = [.. page.Buttons.Select(button =>
            {
                var result = change(button);
                changed |= !ReferenceEquals(result, button);
                return result;
            }).OfType<DeckButton>()],
        })];
        return changed ? this with { Pages = pages } : this;
    }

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
[JsonDerivedType(typeof(AppAction), "app")]
public abstract record DeckAction;

/// <summary>Mostra uma notificação no PC, para conferir se a conexão funciona.</summary>
public sealed record TestAction : DeckAction;

/// <summary>Controla o aplicativo do Spotify, e nenhum outro.</summary>
public sealed record SpotifyAction(SpotifyCommand Command) : DeckAction;

/// <summary>Coloca uma cena do OBS no ar.</summary>
/// <param name="SceneId">Identificador da cena, quando a versão do OBS informa.</param>
public sealed record ObsSceneAction(string Scene, string? SceneId = null) : DeckAction;

/// <summary>Abre um aplicativo da lista feita no PC ou traz a janela dele para a frente.</summary>
/// <param name="App">Identificador na lista. Aqui não há caminho nem comando.</param>
public sealed record AppAction(string App) : DeckAction;

public enum SpotifyCommand
{
    PlayPause,
    Next,
    Previous,
}
