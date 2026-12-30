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

    public ActionGroup Offers { get; } = new("Spotify", DefaultButtons.SpotifyOffers);

    public bool CanHandle(DeckAction action) => action is SpotifyAction;

    public ActionOffer Describe(DeckAction action) =>
        Offers.Offers.FirstOrDefault(offer => offer.Action == action) ?? Offers.Offers[0];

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

    public ButtonState GetState(DeckButton button)
    {
        var state = _player.State;
        var action = (SpotifyAction)button.Action;
        return action.Command switch
        {
            SpotifyCommand.Next => new ButtonState { Available = state.CanGoNext },
            SpotifyCommand.Previous => new ButtonState { Available = state.CanGoBack },
            _ => new ButtonState
            {
                Available = state.IsOpen,
                // Quem escolheu outro desenho para a tecla fica com ele.
                Icon = button.Icon != DefaultButtons.PlayIcon ? null : state.IsPlaying ? "pause" : DefaultButtons.PlayIcon,
                Image = action.HideSong ? null : state.Cover?.Path,
                Name = action.HideSong || state.Title.Length == 0 ? null : state.Title,
            },
        };
    }

    private static ActionResult Refuse(string message) => new(false, message);
}
