namespace MeuDeck.Core.Config;

/// <summary>Botões que já vêm prontos.</summary>
internal static class DefaultButtons
{
    private const string SpotifyGreen = "#1db954";

    public static DeckButton Test { get; } = new("test-connection", "Testar conexão", "signal", "#2f6bff", new TestAction());

    public static IReadOnlyList<DeckButton> Spotify { get; } =
    [
        new("spotify-previous", "Anterior", "previous", SpotifyGreen, new SpotifyAction(SpotifyCommand.Previous)),
        new("spotify-play-pause", "Tocar", "play", SpotifyGreen, new SpotifyAction(SpotifyCommand.PlayPause)),
        new("spotify-next", "Próxima", "next", SpotifyGreen, new SpotifyAction(SpotifyCommand.Next)),
    ];
}
