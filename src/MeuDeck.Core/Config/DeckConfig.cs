using System.Text.Json.Serialization;

namespace MeuDeck.Core.Config;

/// <summary>Conteúdo do arquivo do painel: as páginas e os botões.</summary>
/// <param name="KnownScenes">Cenas do OBS que já ganharam um botão, mesmo que ele tenha sido excluído depois.</param>
/// <param name="Theme">
/// O tema escolhido, ou nulo se a pessoa nunca escolheu um. Um nome que esta versão não conhece aparece como o padrão,
/// em vez de impedir o painel de abrir.
/// </param>
/// <param name="CustomTheme">O tema que a pessoa montou, mesmo que não esteja em uso.</param>
public sealed record DeckConfig(
    int Version, IReadOnlyList<DeckPage> Pages, IReadOnlyList<string>? KnownScenes = null, string? Theme = null,
    CustomTheme? CustomTheme = null)
{
    /// <summary>Aumenta quando o app ganha botões prontos ou muda o formato; ver <see cref="ConfigUpgrade"/>.</summary>
    public const int CurrentVersion = 5;

    public DeckButton? FindButton(string id) =>
        Pages.SelectMany(page => page.Buttons).FirstOrDefault(button => button.Id == id);

    /// <summary>Os botões que abrem um aplicativo.</summary>
    public IEnumerable<DeckButton> ButtonsOf(string appId) =>
        Pages.SelectMany(page => page.Buttons).Where(button => button.Action is AppAction action && action.App == appId);

    /// <summary>
    /// Acrescenta botões do mesmo tipo na página em que esse tipo mais aparece ou, sem nenhum, na primeira.
    /// Entram no fim, para não tirar as outras teclas do lugar; só o de teste continua depois deles.
    /// </summary>
    /// <param name="near">Tipo de ação que devem acompanhar, se não for o deles.</param>
    public DeckConfig AddButtons(IReadOnlyList<DeckButton> added, Type? near = null)
    {
        if (added.Count == 0) return this;
        var kind = near ?? added[0].Action.GetType();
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
        new(CurrentVersion, [DeckPage.CreateMain([.. DefaultButtons.Playback, .. DefaultButtons.VolumeAndMode, DefaultButtons.Test])]);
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
[JsonDerivedType(typeof(MediaAction), "spotify")] // o nome é de quando só havia ele
[JsonDerivedType(typeof(MediaVolumeAction), "mediaVolume")]
[JsonDerivedType(typeof(MediaModeAction), "mediaMode")]
[JsonDerivedType(typeof(ObsSceneAction), "obsScene")]
[JsonDerivedType(typeof(ObsOutputAction), "obsOutput")]
[JsonDerivedType(typeof(ObsMuteAction), "obsMute")]
[JsonDerivedType(typeof(AppAction), "app")]
public abstract record DeckAction;

/// <summary>Mostra uma notificação no PC, para conferir se a conexão funciona.</summary>
public sealed record TestAction : DeckAction;

/// <summary>Controla o que está tocando: o aplicativo do Spotify e nenhum outro ou, no modo YouTube, o navegador.</summary>
/// <param name="HideSong">A tecla mantém a aparência dela, sem a capa e o nome da música.</param>
public sealed record MediaAction(
    MediaCommand Command,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HideSong = false) : DeckAction;

/// <summary>Muda o volume só do que está tocando no modo atual.</summary>
public sealed record MediaVolumeAction(bool Louder) : DeckAction;

/// <summary>Escolhe de quem as teclas de música e vídeo cuidam.</summary>
/// <param name="Mode">Nulo troca para o outro.</param>
public sealed record MediaModeAction(MediaMode? Mode = null) : DeckAction;

/// <summary>Coloca uma cena do OBS no ar.</summary>
/// <param name="SceneId">Identificador da cena, quando a versão do OBS informa.</param>
/// <param name="Collection">Coleção de cenas em que ela foi vista pela última vez.</param>
public sealed record ObsSceneAction(string Scene, string? SceneId = null, string? Collection = null) : DeckAction;

/// <summary>Começa ou encerra a live ou a gravação do OBS.</summary>
public sealed record ObsOutputAction(ObsOutputKind Output) : DeckAction;

/// <summary>Silencia ou reativa uma entrada de som do OBS, como o microfone.</summary>
/// <param name="InputId">Identificador da entrada, quando a versão do OBS informa.</param>
public sealed record ObsMuteAction(string Input, string? InputId = null) : DeckAction;

/// <summary>Abre um aplicativo da lista feita no PC ou traz a janela dele para a frente.</summary>
/// <param name="App">Identificador na lista. Aqui não há caminho nem comando.</param>
public sealed record AppAction(string App) : DeckAction;

public enum MediaCommand
{
    PlayPause,
    Next,
    Previous,
}

public enum MediaMode
{
    Spotify,
    YouTube,
}

public enum ObsOutputKind
{
    Stream,
    Recording,
}
