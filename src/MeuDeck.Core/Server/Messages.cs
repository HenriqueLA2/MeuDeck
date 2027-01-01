using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Editing;
using MeuDeck.Core.Obs;

namespace MeuDeck.Core.Server;

/// <summary>
/// Tudo o que o celular pode dizer: "ping" para medir a conexão, "press" com o identificador de um botão,
/// "catalog" para saber o que pode pôr em uma tecla e "edit" para mudar o painel. Não há campo para
/// comando, caminho ou parâmetro.
/// </summary>
/// <param name="Confirmed">É o segundo toque, pedido pelo PC antes de algo que não se desfaz.</param>
internal sealed record ClientMessage(string Type, long Seq, string? Button = null, DeckEdit? Edit = null, bool Confirmed = false);

internal static class ServerMessages
{
    public static object Hello(string pc, string panelVersion, string device) =>
        new { type = "hello", pc, panelVersion, device };

    /// <summary>O celular recebe a aparência dos botões; o que cada um executa fica no PC.</summary>
    public static object Layout(DeckConfig config) => new
    {
        type = "layout",
        theme = config.Theme ?? PanelTheme.Default,
        config.CustomTheme,
        pages = config.Pages.Select(page => new
        {
            page.Id,
            page.Name,
            buttons = page.Buttons.Select(button => new { button.Id, button.Name, button.Icon, button.Color }),
        }),
    };

    /// <summary>Vai junto em uma mensagem só, para a tecla e o nome da música nunca discordarem.</summary>
    public static object Live(LiveState live)
    {
        var media = live.Media;
        return new
        {
            type = "live",
            live.Buttons,
            nowPlaying = media.Title.Length > 0 ? new { media.Title, media.Artist } : null,
            stream = Describe(live.Obs.Stream),
            recording = Describe(live.Obs.Recording),
        };
    }

    /// <summary>O que o celular pode escolher e o que cada tecla já faz, em palavras.</summary>
    public static object Catalog(long seq, ActionCatalog catalog, DeckConfig config) => new
    {
        type = "catalog",
        seq,
        groups = catalog.Groups.Select(group => new { group.Name, group.Note, actions = group.Offers.Select(offer => Offer(offer)) }),
        buttons = config.Pages.SelectMany(page => page.Buttons).ToDictionary(
            button => button.Id,
            button => catalog.Describe(button.Action) is { } offer ? Offer(offer, catalog.GroupOf(button.Action)) : null),
    };

    public static object Pong(long seq) => new { type = "pong", seq };

    public static object Result(long seq, ActionResult result) =>
        new { type = "result", seq, result.Ok, result.Message, confirm = result.NeedsConfirmation ? true : (bool?)null };

    public static object Result(long seq, EditResult result) => new { type = "result", seq, result.Ok, result.Message, result.Id };

    /// <summary>Aparece na barra do painel, mesmo que não haja uma tecla para isso.</summary>
    private static object? Describe(ObsOutput output) =>
        output.IsRunning ? new { output.Elapsed, output.IsPaused, output.IsReconnecting } : null;

    private static object Offer(ActionOffer offer, string? group = null) =>
        new { offer.Key, group, offer.Label, offer.Name, offer.Icon, offer.Color, offer.IconImage, offer.Note };
}
