using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;

namespace MeuDeck.Core.Server;

/// <summary>
/// Tudo o que o celular pode dizer: "ping" para medir a conexão e "press" com o identificador de um
/// botão. Não há campo para comando, caminho ou parâmetro.
/// </summary>
internal sealed record ClientMessage(string? Type, string? Button, long Seq);

internal static class ServerMessages
{
    public static object Hello(string pc, string panelVersion, string device) =>
        new { type = "hello", pc, panelVersion, device };

    /// <summary>O celular recebe a aparência dos botões; o que cada um executa fica no PC.</summary>
    public static object Layout(DeckConfig config) => new
    {
        type = "layout",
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
        var spotify = live.Spotify;
        return new
        {
            type = "live",
            live.Buttons,
            nowPlaying = spotify.Title.Length > 0 ? new { spotify.Title, spotify.Artist } : null,
        };
    }

    public static object Pong(long seq) => new { type = "pong", seq };

    public static object Result(long seq, ActionResult result) => new { type = "result", seq, result.Ok, result.Message };
}
