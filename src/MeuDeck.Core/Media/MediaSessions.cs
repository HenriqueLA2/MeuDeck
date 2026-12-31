using System.Text.RegularExpressions;
using MeuDeck.Core.Config;

namespace MeuDeck.Core.Media;

/// <summary>Um programa que se apresentou ao Windows como um player.</summary>
/// <param name="App">Código com que ele se identifica, como "Spotify.exe", "Chrome" ou "MSEdge".</param>
/// <param name="IsCurrent">É o que o Windows controlaria com as teclas de mídia de um teclado.</param>
public sealed record MediaSession(string App, bool IsPlaying, bool IsCurrent = false);

/// <summary>Decide de qual programa as teclas cuidam em cada modo.</summary>
public static partial class MediaSessions
{
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

    /// <summary>O Firefox e os navegadores feitos a partir dele se identificam por um código, sem o nome.</summary>
    private static readonly string[] FirefoxFamily = ["firefox", "librewolf", "waterfox", "floorp", "zen"];

    /// <summary>
    /// Posição da sessão a controlar, ou nulo. No modo Spotify, só o aplicativo dele serve; no modo YouTube, qualquer
    /// outro, porque não há uma lista completa de navegadores. Quem está tocando vem primeiro.
    /// </summary>
    /// <param name="last">Quem as teclas controlavam até agora: pausado, ele continua sendo o escolhido.</param>
    public static int? Choose(MediaMode mode, IReadOnlyList<MediaSession> sessions, string? last) => sessions.Index()
        .Where(item => IsSpotify(item.Item.App) == (mode == MediaMode.Spotify))
        .OrderByDescending(item => item.Item.IsPlaying)
        .ThenByDescending(item => item.Item.App == last)
        .ThenByDescending(item => item.Item.IsCurrent)
        .Select(item => (int?)item.Index).FirstOrDefault();

    /// <summary>
    /// O app instalado pelo site se identifica como "Spotify.exe"; o da Microsoft Store, como
    /// "SpotifyAB.SpotifyMusic_...!Spotify". Navegadores usam o nome deles, mesmo tocando o Spotify.
    /// </summary>
    public static bool IsSpotify(string app) => app.Contains("spotify", IgnoreCase);

    /// <summary>Diz se um processo é do programa da sessão. É assim que se acha o volume dele no misturador.</summary>
    /// <param name="process">Nome do processo, sem ".exe".</param>
    public static bool BelongsTo(string app, string process) =>
        FirefoxCode().IsMatch(app) ? FirefoxFamily.Contains(process, StringComparer.OrdinalIgnoreCase)
        : process.Length >= 3 && app.Contains(process, IgnoreCase);

    [GeneratedRegex("^[0-9A-F]{15,16}$")]
    private static partial Regex FirefoxCode();
}
