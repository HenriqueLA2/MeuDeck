using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Editing;

/// <param name="Id">A tecla ou página que o pedido criou ou trouxe de volta, para o celular mostrá-la.</param>
public sealed record EditResult(bool Ok, string? Message = null, string? Id = null);

/// <summary>
/// Muda o painel a pedido do celular. Cada pedido é uma mudança pequena, conferida e gravada na hora:
/// dois celulares podem editar ao mesmo tempo, e o Wi-Fi cair no meio não deixa nada pela metade.
/// </summary>
public sealed class DeckEditor(ConfigStore config, ActionCatalog catalog, ILogger<DeckEditor> logger)
{
    private const int MaxPages = 20;
    private const int MaxButtonsPerPage = 100;
    private const int MaxNameLength = 60;
    private const int MaxDeleted = 20;

    private readonly Lock _gate = new();
    private readonly List<Deleted> _deleted = [];

    public ActionCatalog Catalog => catalog;

    public EditResult Apply(DeckEdit edit)
    {
        lock (_gate)
        {
            try
            {
                string? shown = null;
                Deleted? deleted = null;
                config.Update(current =>
                {
                    (var updated, shown, deleted) = Change(current, edit);
                    return updated;
                });
                if (deleted is not null) Remember(deleted);
                if (edit is Restore) _deleted.RemoveAll(item => item.Id == shown);
                return new EditResult(true, Id: shown);
            }
            catch (EditRefusedException refusal)
            {
                return new EditResult(false, refusal.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "Não foi possível guardar uma mudança no painel.");
                return new EditResult(false, "O PC não conseguiu guardar a mudança. Tente de novo.");
            }
        }
    }

    private Outcome Change(DeckConfig config, DeckEdit edit) => edit switch
    {
        CreateButton create => Create(config, create),
        ChangeButton change => new(Update(config, change)),
        MoveButtons move => new(Move(config, move)),
        DeleteButton delete => Delete(config, FindButton(config, delete.Id)),
        CreatePage create => Create(config, create),
        RenamePage rename => new(config.ChangePage(
            FindPage(config, rename.Id).Id, page => page with { Name = CleanName(rename.Name, page.Name) })),
        MovePage move => new(Move(config, move)),
        DeletePage delete => Delete(config, FindPage(config, delete.Id)),
        Restore restore => new(BringBack(config, restore.Id), restore.Id),
        _ => throw new EditRefusedException("Esta versão do MeuDeck não conhece essa mudança."),
    };

    private Outcome Create(DeckConfig config, CreateButton edit)
    {
        var offer = FindOffer(edit.Action);
        var button = Dress(offer.CreateButton(), edit.Name, edit.Icon, edit.Color, offer);
        return new(Insert(config, FindPage(config, edit.Page).Id, [button], before: null), button.Id);
    }

    private DeckConfig Update(DeckConfig config, ChangeButton edit)
    {
        FindButton(config, edit.Id);
        var chosen = edit.Action is null ? null : FindOffer(edit.Action);
        return config.ChangeButtons(button =>
        {
            if (button.Id != edit.Id) return button;
            var offer = chosen ?? catalog.Describe(button.Action);
            return Dress(chosen is null ? button : button with { Action = chosen.Action }, edit.Name, edit.Icon, edit.Color, offer);
        });
    }

    private static DeckConfig Move(DeckConfig config, MoveButtons edit)
    {
        var buttons = edit.Ids.Distinct().Select(id => FindButton(config, id)).ToList();
        var page = FindPage(config, edit.Page);
        var remaining = config.ChangeButtons(button => buttons.Contains(button) ? null : button);
        return Insert(remaining, page.Id, buttons, edit.Before);
    }

    private static Outcome Delete(DeckConfig config, DeckButton button) => new(
        config.ChangeButtons(other => other.Id == button.Id ? null : other),
        Deleted: new DeletedButton(button, config.PlaceOf(button)));

    private static Outcome Create(DeckConfig config, CreatePage edit)
    {
        if (config.Pages.Count >= MaxPages) throw new EditRefusedException($"O painel já tem {MaxPages} páginas, que é o limite.");
        var page = new DeckPage(Guid.NewGuid().ToString("N"), CleanName(edit.Name, $"Página {config.Pages.Count + 1}"), []);
        return new(config with { Pages = [.. config.Pages, page] }, page.Id);
    }

    private static DeckConfig Move(DeckConfig config, MovePage edit)
    {
        var page = FindPage(config, edit.Id);
        List<DeckPage> pages = [.. config.Pages.Where(other => other.Id != page.Id)];
        var index = pages.FindIndex(other => other.Id == edit.Before);
        pages.Insert(index < 0 ? pages.Count : index, page);
        return config with { Pages = pages };
    }

    private static Outcome Delete(DeckConfig config, DeckPage page)
    {
        if (config.Pages.Count == 1) throw new EditRefusedException("O painel precisa de pelo menos uma página.");
        return new(
            config with { Pages = [.. config.Pages.Where(other => other.Id != page.Id)] },
            Deleted: new DeletedPage(page, config.Pages.TakeWhile(other => other.Id != page.Id).Count()));
    }

    private DeckConfig BringBack(DeckConfig config, string id)
    {
        switch (_deleted.Find(item => item.Id == id))
        {
            case DeletedPage(var page, var index):
                List<DeckPage> pages = [.. config.Pages];
                pages.Insert(Math.Min(index, pages.Count), page);
                return config with { Pages = pages };
            case DeletedButton(var button, var place):
                return config.PutBack(button, place);
            default:
                throw new EditRefusedException("Não dá mais para desfazer.");
        }
    }

    private void Remember(Deleted deleted)
    {
        _deleted.Add(deleted);
        if (_deleted.Count > MaxDeleted) _deleted.RemoveAt(0);
    }

    /// <summary>A ação sai sempre da lista do PC, e nunca do que o celular mandou.</summary>
    private ActionOffer FindOffer(string key) =>
        catalog.Find(key) ?? throw new EditRefusedException("Essa ação não está mais disponível no PC.");

    private static DeckPage FindPage(DeckConfig config, string id) =>
        config.Pages.FirstOrDefault(page => page.Id == id) ?? throw new EditRefusedException("Essa página não existe mais.");

    private static DeckButton FindButton(DeckConfig config, string id) =>
        config.FindButton(id) ?? throw new EditRefusedException("Essa tecla não existe mais.");

    private static DeckConfig Insert(DeckConfig config, string pageId, IReadOnlyList<DeckButton> added, string? before) =>
        config.ChangePage(pageId, page =>
        {
            if (page.Buttons.Count + added.Count > MaxButtonsPerPage)
                throw new EditRefusedException($"Uma página comporta até {MaxButtonsPerPage} teclas. Use outra.");
            var buttons = page.Buttons.ToList();
            var index = buttons.FindIndex(button => button.Id == before);
            buttons.InsertRange(index < 0 ? buttons.Count : index, added);
            return page with { Buttons = buttons };
        });

    private static DeckButton Dress(DeckButton button, string name, string icon, string color, ActionOffer? offer)
    {
        if (!IsIconName(icon) || !IsColor(color)) throw new EditRefusedException("O ícone ou a cor não é válido.");
        return button with { Name = CleanName(name, offer?.Name ?? button.Name), Icon = icon, Color = color.ToLowerInvariant() };
    }

    /// <summary>Uma linha só, sem caracteres invisíveis: o nome também aparece no PC e no registro.</summary>
    private static string CleanName(string name, string whenEmpty)
    {
        var clean = string.Concat(name.Where(letter => !char.IsControl(letter))).Trim();
        if (clean.Length == 0) return whenEmpty;
        if (clean.Length <= MaxNameLength) return clean;
        // Cortar no meio de um emoji deixaria um caractere quebrado no fim.
        return clean[..(char.IsHighSurrogate(clean[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength)].TrimEnd();
    }

    /// <summary>O painel tem a lista de desenhos; aqui basta garantir que é o nome de um.</summary>
    private static bool IsIconName(string text) =>
        text.Length is > 0 and <= 40 && text.All(letter => char.IsAsciiLetterLower(letter) || char.IsAsciiDigit(letter) || letter == '-');

    private static bool IsColor(string text) => text.Length == 7 && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit);

    /// <summary>Interrompe a mudança antes de gravar. A mensagem é mostrada no celular.</summary>
    private sealed class EditRefusedException(string message) : Exception(message);

    /// <param name="Shown">A tecla ou página que o celular deve mostrar.</param>
    private sealed record Outcome(DeckConfig Config, string? Shown = null, Deleted? Deleted = null);

    private abstract record Deleted(string Id);

    private sealed record DeletedButton(DeckButton Button, ButtonPlace Place) : Deleted(Button.Id);

    private sealed record DeletedPage(DeckPage Page, int Index) : Deleted(Page.Id);
}
