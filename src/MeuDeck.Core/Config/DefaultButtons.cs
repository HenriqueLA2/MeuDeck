namespace MeuDeck.Core.Config;

/// <summary>Ações que existem em qualquer PC e os botões que já vêm prontos com elas.</summary>
internal static class DefaultButtons
{
    /// <summary>Desenho que alterna sozinho com o de pausar enquanto a música toca.</summary>
    public const string PlayIcon = "play";

    private const string SpotifyGreen = "#1db954";

    private static readonly ActionOffer PlayPause =
        new("spotify-play-pause", new SpotifyAction(SpotifyCommand.PlayPause), "Tocar", PlayIcon, SpotifyGreen)
        {
            Label = "Tocar ou pausar, com a capa",
            Note = "Com uma música aberta, a tecla mostra a capa e o nome dela.",
        };

    private static readonly ActionOffer Next =
        new("spotify-next", new SpotifyAction(SpotifyCommand.Next), "Próxima", "next", SpotifyGreen) { Label = "Próxima música" };

    private static readonly ActionOffer Previous =
        new("spotify-previous", new SpotifyAction(SpotifyCommand.Previous), "Anterior", "previous", SpotifyGreen) { Label = "Música anterior" };

    public static IReadOnlyList<ActionOffer> SpotifyOffers { get; } =
    [
        PlayPause,
        new("spotify-play-pause-plain", new SpotifyAction(SpotifyCommand.PlayPause, HideSong: true), "Tocar", PlayIcon, SpotifyGreen)
        {
            Label = "Tocar ou pausar, sem a capa",
        },
        Next,
        Previous,
    ];

    public static ActionOffer TestOffer { get; } =
        new("test-connection", new TestAction(), "Testar conexão", "signal", "#2f6bff") { Label = "Mostrar um aviso de teste no PC" };

    public static DeckButton Test { get; } = TestOffer.CreateButton(TestOffer.Key);

    public static IReadOnlyList<DeckButton> Spotify { get; } =
        [.. new[] { Previous, PlayPause, Next }.Select(offer => offer.CreateButton(offer.Key))];
}
