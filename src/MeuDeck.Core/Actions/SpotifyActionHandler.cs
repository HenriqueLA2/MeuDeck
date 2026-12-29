using MeuDeck.Core.Config;
using MeuDeck.Core.Security;
using MeuDeck.Core.Spotify;

namespace MeuDeck.Core.Actions;

public sealed class SpotifyActionHandler : IActionHandler
{
    private readonly ISpotifyPlayer _player;

    public SpotifyActionHandler(ISpotifyPlayer player)
    {
        _player = player;
        player.StateChanged += () => StateChanged?.Invoke();
    }

    public event Action? StateChanged;

    public bool CanHandle(DeckAction action) => action is SpotifyAction;

    public async Task<ActionResult> ExecuteAsync(DeckAction action, PairedDevice device, CancellationToken cancellation)
    {
        var command = ((SpotifyAction)action).Command;
        var state = _player.State;
        if (!state.IsOpen) return Refuse("O Spotify ainda não tocou nada no PC. Abra o app e dê o play uma vez.");
        if (command == SpotifyCommand.Next && !state.CanGoNext) return Refuse("O Spotify não permite avançar agora.");
        if (command == SpotifyCommand.Previous && !state.CanGoBack) return Refuse("O Spotify não permite voltar agora.");

        return await _player.SendAsync(command, cancellation)
            ? new ActionResult(true)
            : Refuse("O Spotify não aceitou o comando.");
    }

    public ButtonState GetState(DeckAction action)
    {
        var state = _player.State;
        return ((SpotifyAction)action).Command switch
        {
            SpotifyCommand.Next => new ButtonState { Available = state.CanGoNext },
            SpotifyCommand.Previous => new ButtonState { Available = state.CanGoBack },
            _ => new ButtonState
            {
                Available = state.IsOpen,
                Icon = state.IsPlaying ? "pause" : "play",
                Image = state.Cover is { } cover ? CoverPath(cover) : null,
                Name = state.Title.Length > 0 ? state.Title : null,
            },
        };
    }

    internal static string CoverPath(CoverImage cover) => $"/api/spotify/cover/{cover.Id}";

    private static ActionResult Refuse(string message) => new(false, message);
}
