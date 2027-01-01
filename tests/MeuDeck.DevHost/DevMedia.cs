using MeuDeck.Core.Config;
using MeuDeck.Core.Images;
using MeuDeck.Core.Media;

namespace MeuDeck.DevHost;

/// <summary>Um Spotify e um navegador de mentira, com capas desenhadas na hora.</summary>
internal sealed class DevMedia : IMediaPlayer
{
    private sealed record Item(string Title, string Artist, PanelImage Cover);

    private sealed class Player(params Item[] items)
    {
        public bool IsOpen { get; set; }

        public bool IsPlaying { get; set; }

        public int Volume { get; set; } = 60;

        public int Position { get; set; }

        public MediaState Describe(bool isOpening) => IsOpen
            ? new MediaState(true, IsPlaying, true, true, items[Position].Title, items[Position].Artist, items[Position].Cover, Volume)
            : MediaState.Closed with { IsOpening = isOpening };

        public void Move(int step) => (Position, IsPlaying) = ((Position + step + items.Length) % items.Length, true);
    }

    private readonly Player _spotify = new(
        new("Águas de março", "Elis Regina e Tom Jobim", DrawCover(0x1B4965, 0xF4A259)),
        new("Uma música de nome bem comprido, só para testar", "Artista Um, Artista Dois, Artista Três", DrawCover(0x7B2D8B, 0xFF8FA3)),
        new("Sol", "Banda", DrawCover(0xFFE66D, 0xF25F5C)));
    private readonly Player _browser = new(
        new("Como afinar um violão", "Canal de música", DrawCover(0x264653, 0xE9C46A)),
        new("Receita de pão caseiro", "Cozinha de casa", DrawCover(0x9C6644, 0xEDE0D4)));
    private bool _isOpening;

    public MediaMode Mode { get; set; }

    public MediaState State => Current.Describe(_isOpening && Mode == MediaMode.Spotify);

    public string Details => "de desenvolvimento";

    /// <summary>Quanto o Spotify leva para abrir e começar a tocar.</summary>
    public TimeSpan OpeningTime { get; set; } = TimeSpan.FromMilliseconds(600);

    public event Action? StateChanged;

    private Player Current => Mode == MediaMode.Spotify ? _spotify : _browser;

    /// <summary>Começa a tocar, como se alguém tivesse dado o play no PC.</summary>
    public void Start(MediaMode mode)
    {
        var player = mode == MediaMode.Spotify ? _spotify : _browser;
        player.IsOpen = player.IsPlaying = true;
        StateChanged?.Invoke();
    }

    public void CloseSpotify()
    {
        _spotify.IsOpen = _spotify.IsPlaying = false;
        StateChanged?.Invoke();
    }

    public Task<bool> SendAsync(MediaCommand command, CancellationToken cancellation)
    {
        if (command == MediaCommand.PlayPause) Current.IsPlaying = !Current.IsPlaying;
        else Current.Move(command == MediaCommand.Next ? 1 : -1);
        StateChanged?.Invoke();
        return Task.FromResult(true);
    }

    public Task<bool> SetVolumeAsync(int volume, CancellationToken cancellation)
    {
        Current.Volume = volume;
        StateChanged?.Invoke();
        return Task.FromResult(true);
    }

    public Task<bool> OpenSpotifyAsync(CancellationToken cancellation)
    {
        _isOpening = true;
        StateChanged?.Invoke();
        _ = Task.Delay(OpeningTime, CancellationToken.None).ContinueWith(_ =>
        {
            _isOpening = false;
            Start(MediaMode.Spotify);
        }, TaskScheduler.Default);
        return Task.FromResult(true);
    }

    public void Refresh()
    {
        // Aqui, nada muda sem que alguém avise.
    }

    /// <summary>Dois círculos sobre um fundo.</summary>
    private static PanelImage DrawCover(int background, int foreground) => DevImage.Draw(200, (x, y) =>
        0xFF000000 | (uint)(DevImage.IsInside(x - 60, y - 80, 70) ^ DevImage.IsInside(x - 130, y - 120, 60) ? foreground : background));
}
