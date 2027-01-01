using MeuDeck.Core.Config;
using MeuDeck.Core.Media;

namespace MeuDeck.Core.Actions;

/// <summary>As teclas de música e vídeo, que cuidam do Spotify ou do navegador, conforme o modo.</summary>
public sealed class MediaActionHandler(MediaRemote media) : IActionHandler
{
    public ActionGroup Offers { get; } = new("Música e vídeo", DefaultButtons.MediaOffers);

    private bool IsSpotify => media.Mode == MediaMode.Spotify;

    public bool CanHandle(DeckAction action) => action is MediaAction or MediaVolumeAction or MediaModeAction;

    public ActionOffer Describe(DeckAction action) =>
        Offers.Offers.FirstOrDefault(offer => offer.Action == action) ?? Offers.Offers[0];

    public Task<ActionResult> ExecuteAsync(DeckAction action, Press press, CancellationToken cancellation) => action switch
    {
        MediaModeAction mode => Task.FromResult(SwitchTo(mode.Mode ?? (IsSpotify ? MediaMode.YouTube : MediaMode.Spotify))),
        MediaVolumeAction volume => ChangeVolumeAsync(volume.Louder, cancellation),
        _ => SendAsync(((MediaAction)action).Command, cancellation),
    };

    public ButtonState GetState(DeckButton button) => button.Action switch
    {
        MediaModeAction { Mode: { } mode } => new ButtonState { Open = mode == media.Mode },
        MediaModeAction => FollowMode(button, new ButtonState
        {
            Name = button.Name != DefaultButtons.ModeName ? null : IsSpotify ? "Modo Spotify" : "Modo YouTube",
            Icon = button.Icon != DefaultButtons.SpotifyIcon || IsSpotify ? null : DefaultButtons.YouTubeIcon,
        }),
        MediaVolumeAction => FollowMode(button, new ButtonState
        {
            Available = media.State.Volume is not null,
            Name = media.State.Volume is { } volume ? $"{volume}%" : null,
        }),
        _ => FollowMode(button, DescribePlayback(button, (MediaAction)button.Action)),
    };

    private ActionResult SwitchTo(MediaMode mode)
    {
        media.Switch(mode);
        return new ActionResult(true);
    }

    private async Task<ActionResult> SendAsync(MediaCommand command, CancellationToken cancellation)
    {
        var state = media.State;
        if (!state.IsOpen && IsSpotify && command == MediaCommand.PlayPause)
        {
            return await media.OpenSpotifyAsync(cancellation)
                ? new ActionResult(true, "Abrindo o Spotify.")
                : Refuse("O Spotify não está instalado neste PC.");
        }
        if (!state.IsOpen) return RefuseClosed();
        if (command == MediaCommand.Next && !state.CanGoNext) return Refuse(IsSpotify ? "O Spotify não permite avançar agora." : "Este vídeo não permite avançar.");
        if (command == MediaCommand.Previous && !state.CanGoBack) return Refuse(IsSpotify ? "O Spotify não permite voltar agora." : "Este vídeo não permite voltar.");

        return await media.SendAsync(command, cancellation)
            ? new ActionResult(true)
            : Refuse(IsSpotify ? "O Spotify não aceitou o comando." : "O navegador não aceitou o comando.");
    }

    private async Task<ActionResult> ChangeVolumeAsync(bool louder, CancellationToken cancellation)
    {
        if (media.State.Volume is not { } volume) return RefuseClosed();
        return await media.SetVolumeAsync(VolumeSteps.Next(volume, louder), cancellation)
            ? new ActionResult(true)
            : Refuse("O Windows não deixou mudar o volume.");
    }

    private ButtonState DescribePlayback(DeckButton button, MediaAction action)
    {
        var state = media.State;
        return action.Command switch
        {
            MediaCommand.Next => new ButtonState { Available = state.CanGoNext },
            MediaCommand.Previous => new ButtonState { Available = state.CanGoBack },
            // Fechado, o Spotify fica à meia-luz, como um aplicativo: tocar abre.
            _ when !state.IsOpen && IsSpotify => new ButtonState
            {
                Open = false,
                Busy = state.IsOpening ? true : null,
                Name = state.IsOpening ? "Abrindo o Spotify" : null,
            },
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

    /// <summary>As teclas prontas mudam de cor com o modo. Quem escolheu outra cor fica com ela.</summary>
    private ButtonState FollowMode(DeckButton button, ButtonState state) =>
        IsSpotify || button.Color != DefaultButtons.SpotifyGreen ? state : state with { Color = DefaultButtons.YouTubeRed };

    private ActionResult RefuseClosed() => Refuse(IsSpotify
        ? "O Spotify ainda não tocou nada no PC. Comece pela tecla de tocar."
        : "Nenhum vídeo tocando no PC. Comece um no navegador, e as teclas passam a cuidar dele.");

    private static ActionResult Refuse(string message) => new(false, message);
}
