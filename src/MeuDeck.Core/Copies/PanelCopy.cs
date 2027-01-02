using System.Text.Json;
using MeuDeck.Core.Config;

namespace MeuDeck.Core.Copies;

/// <param name="Icon">A imagem do ícone, ou nulo se o aplicativo não tem uma.</param>
public sealed record CopiedApp(string Id, string Name, string Target, byte[]? Icon = null);

/// <summary>
/// Um painel guardado em arquivo: as páginas, as teclas e os aplicativos delas. PIN, celulares e redes ficam de
/// fora, porque só valem neste PC, e quem recebesse o arquivo ganharia acesso a ele.
/// </summary>
/// <param name="Photo">A foto do tema Personalizado, se ele tem uma.</param>
public sealed record PanelCopy(
    int Version, DateTimeOffset SavedAt, DeckConfig Panel, IReadOnlyList<CopiedApp> Apps, byte[]? Photo = null)
{
    public const string Extension = ".meudeck";

    private const int CurrentVersion = 1;
    /// <summary>Muito além de um painel cheio de ícones: evita ler por engano um arquivo enorme.</summary>
    private const long MaxBytes = 30 * 1024 * 1024;
    private const int MaxNameLength = 60;

    // Bem acima de qualquer painel de verdade. Dezenas de milhares de teclas travariam o celular.
    private const int MaxPages = 100;
    private const int MaxButtons = 3000;
    private const int MaxApps = 1000;

    public static PanelCopy Create(DateTimeOffset savedAt, DeckConfig panel, IReadOnlyList<CopiedApp> apps, byte[]? photo = null) =>
        new(CurrentVersion, savedAt, panel, apps, photo);

    /// <exception cref="DataFileException">Não é uma cópia que esta versão entenda. A mensagem é para a pessoa.</exception>
    public static PanelCopy Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxBytes) throw NotACopy();
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), DeckJson.Tolerant);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("panel", out var panel)) throw NotACopy();
            if (DeckJson.VersionOf(root) > CurrentVersion || DeckJson.VersionOf(panel) > DeckConfig.CurrentVersion)
                throw new DataFileException("Esta cópia foi feita por uma versão mais nova do MeuDeck. Atualize o programa e tente de novo.", canRetry: false);

            var copy = document.Deserialize<PanelCopy>(DeckJson.File) ?? throw NotACopy();
            // Um lugar vazio em uma lista ("null") passa pela leitura, e só aqui dá para perceber.
            if (copy.Panel.Pages.Any(page => page is null || page.Buttons.Any(button => button is null))) throw NotACopy();
            if (copy.Panel.Pages.Count > MaxPages || copy.Panel.Pages.Sum(page => page.Buttons.Count) > MaxButtons || copy.Apps.Count > MaxApps)
                throw new DataFileException("Esta cópia tem páginas, teclas ou aplicativos demais para um painel.", canRetry: false);
            // O identificador dá nome ao arquivo do ícone. Um inventado poderia apontar para fora da pasta.
            if (copy.Apps.Any(app => app is null || !Guid.TryParseExact(app.Id, "N", out _))) throw NotACopy();
            // Os nomes dos aplicativos entram na pergunta feita à pessoa: não podem trazer linhas inteiras de texto.
            return copy with
            {
                Panel = ConfigUpgrade.Apply(copy.Panel),
                Apps = [.. copy.Apps.Select(app => app with { Name = CleanText.OneLine(app.Name, MaxNameLength) ?? "Sem nome" })],
            };
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw NotACopy(ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataFileException("Não deu para ler este arquivo. Veja se outro programa está usando ele.", canRetry: true, ex);
        }
    }

    /// <exception cref="IOException">O disco não aceitou.</exception>
    public void Write(string path) => SafeFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(this, DeckJson.File));

    private static DataFileException NotACopy(Exception? inner = null) =>
        new("Este arquivo não é uma cópia do painel, ou está estragado.", canRetry: false, inner);
}
