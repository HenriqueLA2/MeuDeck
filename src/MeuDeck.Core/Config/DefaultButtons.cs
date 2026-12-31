namespace MeuDeck.Core.Config;

/// <summary>Ações que existem em qualquer PC e os botões que já vêm prontos com elas.</summary>
internal static class DefaultButtons
{
    /// <summary>Desenho que alterna sozinho com o de pausar enquanto a música toca.</summary>
    public const string PlayIcon = "play";

    /// <summary>Nome que a tecla de modo troca pelo do modo atual.</summary>
    public const string ModeName = "Modo";
    public const string SpotifyIcon = "music";
    public const string YouTubeIcon = "tv-play";

    /// <summary>As cores das teclas prontas em cada modo.</summary>
    public const string SpotifyGreen = "#1db954";
    public const string YouTubeRed = "#e5383b";

    private const string VolumeNote = "Muda só o volume do Spotify ou, no modo YouTube, o do navegador inteiro. O resto do PC fica como está.";

    private static readonly ActionOffer PlayPause =
        new("spotify-play-pause", new MediaAction(MediaCommand.PlayPause), "Tocar", PlayIcon, SpotifyGreen)
        {
            Label = "Tocar ou pausar, com a capa",
            Note = "Com algo tocando, a tecla mostra a capa e o nome. Com o Spotify fechado, ela o abre já tocando.",
        };

    private static readonly ActionOffer Next =
        new("spotify-next", new MediaAction(MediaCommand.Next), "Próxima", "next", SpotifyGreen)
        {
            Label = "Próxima música ou vídeo",
            Note = "No YouTube, ela pula para o fim do vídeo, e o site segue para o próximo da lista ou da reprodução automática.",
        };

    private static readonly ActionOffer Previous =
        new("spotify-previous", new MediaAction(MediaCommand.Previous), "Anterior", "previous", SpotifyGreen)
        {
            Label = "Música ou vídeo anterior",
            Note = "No YouTube, ela volta ao começo do vídeo.",
        };

    private static readonly ActionOffer VolumeDown =
        new("media-volume-down", new MediaVolumeAction(Louder: false), "Volume −", "volume-down", SpotifyGreen)
        {
            Label = "Abaixar o volume", Note = VolumeNote,
        };

    private static readonly ActionOffer VolumeUp =
        new("media-volume-up", new MediaVolumeAction(Louder: true), "Volume +", "volume-up", SpotifyGreen)
        {
            Label = "Aumentar o volume", Note = VolumeNote,
        };

    private static readonly ActionOffer SwitchMode =
        new("media-mode", new MediaModeAction(), ModeName, SpotifyIcon, SpotifyGreen)
        {
            Label = "Trocar entre Spotify e YouTube",
            Note = "Escolhe de quem cuidam as teclas de tocar, avançar, voltar e volume. Elas ficam vermelhas no modo YouTube.",
        };

    public static IReadOnlyList<ActionOffer> MediaOffers { get; } =
    [
        PlayPause,
        new("spotify-play-pause-plain", new MediaAction(MediaCommand.PlayPause, HideSong: true), "Tocar", PlayIcon, SpotifyGreen)
        {
            Label = "Tocar ou pausar, sem a capa",
        },
        Next,
        Previous,
        VolumeDown,
        VolumeUp,
        SwitchMode,
        new("media-mode-spotify", new MediaModeAction(MediaMode.Spotify), "Spotify", SpotifyIcon, SpotifyGreen) { Label = "Usar o modo Spotify" },
        new("media-mode-youtube", new MediaModeAction(MediaMode.YouTube), "YouTube", YouTubeIcon, YouTubeRed) { Label = "Usar o modo YouTube" },
    ];

    public static ActionOffer TestOffer { get; } =
        new("test-connection", new TestAction(), "Testar conexão", "signal", "#2f6bff") { Label = "Mostrar um aviso de teste no PC" };

    public static DeckButton Test { get; } = TestOffer.CreateButton(TestOffer.Key);

    public static IReadOnlyList<DeckButton> Playback { get; } = CreateButtons(Previous, PlayPause, Next);

    public static IReadOnlyList<DeckButton> VolumeAndMode { get; } = CreateButtons(VolumeDown, VolumeUp, SwitchMode);

    private static IReadOnlyList<DeckButton> CreateButtons(params ActionOffer[] offers) => [.. offers.Select(offer => offer.CreateButton(offer.Key))];
}
