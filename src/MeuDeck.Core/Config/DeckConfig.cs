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

    /// <summary>Os botões que abrem um aplicativo.</summary>
    public IEnumerable<DeckButton> ButtonsOf(string appId) =>
        Pages.SelectMany(page => page.Buttons).Where(button => button.Action is AppAction action && action.App == appId);

    /// <summary>
    /// Acrescenta botões do mesmo tipo na página em que esse tipo mais aparece ou, sem nenhum, na primeira.
    /// Entram no fim, para não tirar as outras teclas do lugar; só o de teste continua depois deles.
    /// </summary>
    public DeckConfig AddButtons(IReadOnlyList<DeckButton> added)
    {
        if (added.Count == 0) return this;
        var kind = added[0].Action.GetType();
        var home = Pages.MaxBy(page => page.Buttons.Count(button => button.Action.GetType() == kind));
        return ChangePage(home!.Id, page =>
        {
            var buttons = page.Buttons.ToList();
            buttons.InsertRange(buttons is [.., { Action: TestAction }] ? buttons.Count - 1 : buttons.Count, added);
            return page with { Buttons = buttons };
        });
    }

    public DeckConfig ChangePage(string id, Func<DeckPage, DeckPage> change) =>
        this with { Pages = [.. Pages.Select(page => page.Id == id ? change(page) : page)] };

    /// <summary>Onde o botão está, para poder voltar ao mesmo lugar depois de retirado.</summary>
    public ButtonPlace PlaceOf(DeckButton button)
    {
        var page = Pages.First(page => page.Buttons.Contains(button));
        return new ButtonPlace(page.Id, page.Buttons.TakeWhile(other => other != button).Count());
    }

    /// <summary>
    /// Devolve um botão ao lugar de antes ou, se a página não existe mais, ao começo do painel. Um que já voltou de
    /// outro jeito, com uma cópia restaurada, fica como está.
    /// </summary>
    public DeckConfig PutBack(DeckButton button, ButtonPlace place)
    {
        if (FindButton(button.Id) is not null) return this;
        return ChangePage((Pages.FirstOrDefault(page => page.Id == place.Page) ?? Pages[0]).Id, page =>
        {
            var buttons = page.Buttons.ToList();
            buttons.Insert(Math.Min(place.Index, buttons.Count), button);
            return page with { Buttons = buttons };
        });
    }

    /// <summary>O mesmo que <see cref="PutBack(DeckButton, ButtonPlace)"/>, para uma página inteira.</summary>
    public DeckConfig PutBack(DeckPage page, int index)
    {
        if (Pages.Any(other => other.Id == page.Id)) return this;
        List<DeckPage> pages = [.. Pages];
        pages.Insert(Math.Min(index, pages.Count), page with { Buttons = [.. page.Buttons.Where(button => FindButton(button.Id) is null)] });
        return this with { Pages = pages };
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
        new(CurrentVersion, [DeckPage.CreateMain([.. DefaultButtons.Spotify, DefaultButtons.Test])]);
}

public sealed record DeckPage(string Id, string Name, IReadOnlyList<DeckButton> Buttons)
{
    public static DeckPage CreateMain(IReadOnlyList<DeckButton> buttons) => new("main", "Principal", buttons);
}

public sealed record DeckButton(string Id, string Name, string Icon, string Color, DeckAction Action);

public sealed record ButtonPlace(string Page, int Index);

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
/// <param name="HideSong">A tecla mantém a aparência dela, sem a capa e o nome da música.</param>
public sealed record SpotifyAction(
    SpotifyCommand Command,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HideSong = false) : DeckAction;

/// <summary>Coloca uma cena do OBS no ar.</summary>
/// <param name="SceneId">Identificador da cena, quando a versão do OBS informa.</param>
/// <param name="Collection">Coleção de cenas em que ela foi vista pela última vez.</param>
public sealed record ObsSceneAction(string Scene, string? SceneId = null, string? Collection = null) : DeckAction;

/// <summary>Abre um aplicativo da lista feita no PC ou traz a janela dele para a frente.</summary>
/// <param name="App">Identificador na lista. Aqui não há caminho nem comando.</param>
public sealed record AppAction(string App) : DeckAction;

public enum SpotifyCommand
{
    PlayPause,
    Next,
    Previous,
}
