using MeuDeck.Core.Config;
using MeuDeck.Core.Images;
using MeuDeck.Core.Spotify;

namespace MeuDeck.DevHost;

/// <summary>Um Spotify de mentira, com três músicas e capas desenhadas na hora.</summary>
internal sealed class DevSpotify : ISpotifyPlayer
{
    private static readonly (string Title, string Artist, PanelImage Cover)[] Songs =
    [
        ("Águas de março", "Elis Regina e Tom Jobim", DrawCover(0x1B4965, 0xF4A259)),
        ("Uma música de nome bem comprido, só para testar", "Artista Um, Artista Dois, Artista Três", DrawCover(0x7B2D8B, 0xFF8FA3)),
        ("Sol", "Banda", DrawCover(0xFFE66D, 0xF25F5C)),
    ];

    private int _song;

    public SpotifyState State { get; private set; } = SpotifyState.Closed;

    public string Details => "de desenvolvimento";

    public event Action? StateChanged;

    public void Open() => Show(isPlaying: true);

    public void Close()
    {
        State = SpotifyState.Closed;
        StateChanged?.Invoke();
    }

    public Task<bool> SendAsync(SpotifyCommand command, CancellationToken cancellation)
    {
        if (command != SpotifyCommand.PlayPause)
            _song = (_song + (command == SpotifyCommand.Next ? 1 : Songs.Length - 1)) % Songs.Length;
        Show(command != SpotifyCommand.PlayPause || !State.IsPlaying);
        return Task.FromResult(true);
    }

    private void Show(bool isPlaying)
    {
        var (title, artist, cover) = Songs[_song];
        State = new SpotifyState(true, isPlaying, true, true, title, artist, cover);
        StateChanged?.Invoke();
    }

    /// <summary>Dois círculos sobre um fundo.</summary>
    private static PanelImage DrawCover(int background, int foreground) => DevImage.Draw(200, (x, y) =>
        0xFF000000 | (uint)(DevImage.IsInside(x - 60, y - 80, 70) ^ DevImage.IsInside(x - 130, y - 120, 60) ? foreground : background));
}
