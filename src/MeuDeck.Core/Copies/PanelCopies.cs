using MeuDeck.Core.Apps;
using MeuDeck.Core.Config;
using MeuDeck.Core.Images;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Copies;

/// <summary>Uma cópia que o MeuDeck guardou sozinho.</summary>
public sealed record KeptCopy(string Path, PanelCopy Copy);

/// <summary>
/// Guarda o painel de antes das mudanças que perdem alguma coisa, para a pessoa poder voltar atrás dias depois, e
/// restaura uma cópia. O "Desfazer" do celular cuida dos primeiros segundos; isto cuida do resto.
/// </summary>
public sealed class PanelCopies
{
    private const int RecentCopies = 8;
    private const int DailyCopies = 14;
    private const string NamePattern = "????-??-?? ??-??-??";
    /// <summary>Arrumar o painel gera dezenas de mudanças seguidas. Uma cópia por leva basta.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private readonly string _folder;
    private readonly ConfigStore _config;
    private readonly AllowedApps _apps;
    private readonly ThemePhoto _photo;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private DateTimeOffset _keptAt = DateTimeOffset.MinValue;

    public PanelCopies(
        string folder, ConfigStore config, AllowedApps apps, ThemePhoto photo, TimeProvider time, ILogger<PanelCopies> logger)
    {
        (_folder, _config, _apps, _photo, _time, _logger) = (folder, config, apps, photo, time, logger);
        config.Changing += (before, after) =>
        {
            if (Loses(before, after)) Keep(before);
        };
        apps.Shrinking += () => Keep(config.Current);
    }

    /// <summary>O painel como está agora, para salvar em um arquivo.</summary>
    public PanelCopy TakeCopy() => TakeCopy(_config.Current);

    /// <summary>As cópias guardadas, da mais recente para a mais antiga.</summary>
    public IReadOnlyList<KeptCopy> ReadKept()
    {
        List<KeptCopy> copies = [];
        foreach (var path in FindFiles())
        {
            try
            {
                copies.Add(new KeptCopy(path, PanelCopy.Read(path)));
            }
            catch (DataFileException ex)
            {
                _logger.LogWarning(ex, "A cópia {Arquivo} não pôde ser lida.", Path.GetFileName(path));
            }
        }
        return copies;
    }

    /// <summary>
    /// Troca o painel pelo da cópia. O de agora também fica guardado, para a pessoa poder desistir. Se isso não der
    /// certo, nada muda.
    /// </summary>
    /// <exception cref="IOException">O disco não aceitou.</exception>
    public void Restore(PanelCopy copy)
    {
        var before = TakeCopy();
        lock (_gate) Write(before.Panel);
        try
        {
            PutInPlace(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // As teclas de um painel com os aplicativos do outro não funcionariam.
            UndoRestore(before);
            throw;
        }
        _logger.LogInformation("Painel restaurado da cópia de {Data}.", copy.SavedAt);
    }

    private void UndoRestore(PanelCopy before)
    {
        try
        {
            PutInPlace(before);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Uma restauração parou no meio, e não foi possível desfazê-la.");
        }
    }

    private void PutInPlace(PanelCopy copy)
    {
        _apps.Restore(copy.Apps);
        // Uma cópia de antes dos temas, ou de antes do Personalizado, não diz como ele era: o de agora continua.
        var theme = copy.Panel.CustomTheme;
        if (theme is not null)
        {
            var photo = copy.Photo is { } content ? _photo.Receive(content) : null;
            if (photo is not null) _photo.Keep(photo.Id);
            theme = theme with { Photo = photo?.Id };
        }
        _config.Update(current => copy.Panel with { Theme = copy.Panel.Theme ?? current.Theme, CustomTheme = theme ?? current.CustomTheme });
        if (theme is { Photo: null }) _photo.Forget();
    }

    /// <summary>Só acrescentar, como quando o OBS ganha uma cena, não perde nada.</summary>
    private static bool Loses(DeckConfig before, DeckConfig after) => !before.Pages.All(page => after.Pages.Any(other =>
        other.Id == page.Id && other.Name == page.Name && ContainsInOrder(other.Buttons, page.Buttons)));

    private static bool ContainsInOrder(IReadOnlyList<DeckButton> all, IReadOnlyList<DeckButton> wanted)
    {
        var found = 0;
        foreach (var button in all)
        {
            if (found < wanted.Count && button == wanted[found]) found++;
        }
        return found == wanted.Count;
    }

    private PanelCopy TakeCopy(DeckConfig panel) => PanelCopy.Create(
        _time.GetLocalNow(), panel, _apps.Copy(), panel.CustomTheme?.Photo is { } photo ? _photo.Find(photo)?.Content : null);

    private void Keep(DeckConfig panel)
    {
        lock (_gate)
        {
            if (_time.GetUtcNow() - _keptAt < Interval) return;
            try
            {
                Write(panel);
                Thin();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A mudança que a pessoa pediu vale mais que a cópia.
                _logger.LogError(ex, "Não foi possível guardar uma cópia do painel.");
            }
        }
    }

    private void Write(DeckConfig panel)
    {
        Directory.CreateDirectory(_folder);
        TakeCopy(panel).Write(Path.Combine(_folder, $"{_time.GetLocalNow():yyyy-MM-dd HH-mm-ss}{PanelCopy.Extension}"));
        _keptAt = _time.GetUtcNow();
    }

    /// <summary>Ficam as mais recentes e, das mais antigas, a última de cada dia.</summary>
    private void Thin()
    {
        var files = FindFiles();
        var daily = files.GroupBy(file => Path.GetFileName(file)[.."yyyy-MM-dd".Length]).Take(DailyCopies).Select(day => day.First());
        foreach (var old in files.Skip(RecentCopies).Except(daily)) File.Delete(old);
    }

    /// <summary>O nome é a data, então a ordem dos nomes é a do tempo.</summary>
    private List<string> FindFiles() => Directory.Exists(_folder)
        ? [.. Directory.GetFiles(_folder, NamePattern + PanelCopy.Extension).OrderDescending(StringComparer.Ordinal)]
        : [];
}
