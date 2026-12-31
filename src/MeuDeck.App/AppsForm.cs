using System.Diagnostics;
using System.Globalization;
using MeuDeck.App.Platform;
using MeuDeck.Core;
using MeuDeck.Core.Apps;

namespace MeuDeck.App;

/// <summary>Escolha dos aplicativos que o celular pode abrir.</summary>
internal sealed class AppsForm : Form
{
    private const int ContentWidth = 440;
    private const int MinListHeight = 120;
    private const int IconSize = 26;
    private const int IconGap = 7;
    private const int IconsPerUpdate = 12;

    private readonly DeckRuntime _runtime;
    private readonly DesktopApps _desktop;
    private readonly CancellationTokenSource _closed = new();
    private readonly List<Entry> _entries = [];
    private readonly ImageList _icons = new() { ColorDepth = ColorDepth.Depth32Bit };
    private readonly TextBox _search = new() { AccessibleName = "Procurar", PlaceholderText = "Procurar", Width = ContentWidth, Margin = new Padding(0, 10, 0, 8) };
    private readonly CheckList _list = new()
    {
        AccessibleName = "Aplicativos", CheckBoxes = true, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None,
        MultiSelect = false, Margin = Padding.Empty, Size = new Size(ContentWidth, 400), View = View.Details,
    };
    private readonly Label _count = new() { AutoSize = true, Margin = new Padding(0, 8, 0, 0), Text = "Procurando os aplicativos do PC" };
    private readonly Button _add = CreateButton("Adicionar outro programa");
    private readonly Button _save = CreateButton("Salvar");
    private bool _isFilling;

    private AppsForm(DeckRuntime runtime, DesktopApps desktop, Icon icon)
    {
        (_runtime, _desktop) = (runtime, desktop);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        Icon = icon;
        MaximizeBox = MinimizeBox = false;
        Padding = new Padding(20);
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Escolher aplicativos";

        var cancel = CreateButton("Cancelar");
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Margin = Padding.Empty;
        CancelButton = cancel;
        _save.Enabled = _add.Enabled = false;
        _list.Columns.Add("Nome");
        _list.SmallImageList = _icons;

        var buttons = new TableLayoutPanel
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 14, 0, 0),
        };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // empurra Salvar e Cancelar para a direita
        buttons.Controls.Add(_add, 0, 0);
        buttons.Controls.Add(_save, 1, 0);
        buttons.Controls.Add(cancel, 2, 0);

        var layout = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
        };
        layout.Controls.AddRange(
        [
            new Label
            {
                AutoSize = true, Margin = Padding.Empty, MaximumSize = new Size(ContentWidth, 0),
                Text = "Marque os aplicativos que o celular pode abrir. Cada um vira uma tecla no painel.",
            },
            _search, _list, _count, buttons,
        ]);
        Controls.Add(layout);

        _search.TextChanged += (_, _) => Fill();
        _list.ItemChecked += (_, e) => OnChecked(e.Item);
        _add.Click += (_, _) => AddProgram();
        // Depois do clique: a pergunta aqui dentro travaria um leitor de tela até ser respondida.
        _save.Click += (_, _) => BeginInvoke(async () => await SaveAsync());
    }

    private AllowedApps Allowed => _runtime.Apps;

    public static void Open(DeckRuntime runtime, DesktopApps desktop, Icon icon) =>
        SingleDialog.Show(() => new AppsForm(runtime, desktop, icon));

    /// <summary>Com a tela muito ampliada, a lista encolhe para os botões continuarem à vista.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var excess = Height - Screen.FromControl(this).WorkingArea.Height;
        if (excess <= 0) return;
        _list.Height = Math.Max(LogicalToDeviceUnits(MinListHeight), _list.Height - excess);
        CenterToScreen();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var size = LogicalToDeviceUnits(IconSize);
        _icons.ImageSize = new Size(size + LogicalToDeviceUnits(IconGap), size);
        ActiveControl = _list; // com o foco na busca, o "Procurar" dela não apareceria
        _list.Columns[0].Width = _list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;

        IReadOnlyList<InstalledApp> installed = [];
        var problem = "";
        try
        {
            installed = await _desktop.ReadInstalledAsync();
        }
        catch (Exception ex) when (WinApi.IsFailure(ex))
        {
            problem = "O Windows não informou os aplicativos instalados. Use \"Adicionar outro programa\".";
        }
        if (_closed.IsCancellationRequested) return;
        AddEntries(installed);
        _save.Enabled = _add.Enabled = true;
        Fill();
        if (problem.Length > 0) _count.Text = problem;
        await LoadIconsAsync([.. _entries], size);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closed.Cancel();
            _icons.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>Os já permitidos vêm primeiro, inclusive os que não estão no Menu Iniciar.</summary>
    private void AddEntries(IReadOnlyList<InstalledApp> installed)
    {
        _entries.AddRange(Allowed.All.Select(app => new Entry(app.Name, app.Target) { IsChecked = true }));
        var known = _entries.Select(entry => entry.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _entries.AddRange(installed
            .Where(app => known.Add(app.Target))
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(app => new Entry(app.Name, app.Target)));
    }

    private void Fill()
    {
        _isFilling = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var entry in _entries.Where(IsWanted))
            _list.Items.Add(new ListViewItem(entry.Name, entry.ImageIndex) { Checked = entry.IsChecked, Tag = entry });
        _list.EndUpdate();
        _isFilling = false;
        ShowCount();
    }

    /// <summary>Encontra "Música" também para quem digita "musica".</summary>
    private bool IsWanted(Entry entry) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(
        entry.Name, _search.Text.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void OnChecked(ListViewItem item)
    {
        if (_isFilling || item.Tag is not Entry entry) return;
        entry.IsChecked = item.Checked;
        ShowCount();
    }

    private void ShowCount() => _count.Text = _entries.Count(entry => entry.IsChecked) switch
    {
        0 => "Nenhum marcado",
        1 => "1 marcado",
        var count => $"{count} marcados",
    };

    private async void AddProgram()
    {
        using var dialog = new OpenFileDialog { Filter = "Programas|*.exe;*.lnk", Title = "Escolher um programa" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var entry = _entries.Find(known => known.Target.Equals(dialog.FileName, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            var description = FileVersionInfo.GetVersionInfo(dialog.FileName).FileDescription;
            entry = new Entry(string.IsNullOrWhiteSpace(description) ? Path.GetFileNameWithoutExtension(dialog.FileName) : description, dialog.FileName);
            _entries.Insert(0, entry);
        }
        entry.IsChecked = true;
        _search.Clear();
        Fill();
        await LoadIconsAsync([entry], _icons.ImageSize.Height);
    }

    /// <summary>Os nomes aparecem na hora; os ícones chegam aos poucos, sem travar a janela.</summary>
    private Task LoadIconsAsync(IReadOnlyList<Entry> entries, int size) => StaThread.Run(() =>
    {
        foreach (var group in entries.Chunk(IconsPerUpdate))
        {
            var loaded = new List<(Entry Entry, Bitmap Icon)>();
            foreach (var entry in group)
            {
                if (_closed.IsCancellationRequested) return false;
                if (AppIcons.Read(entry.Target, size) is { } icon) loaded.Add((entry, icon));
            }
            try
            {
                Invoke(() => ShowIcons(loaded, size));
            }
            catch (InvalidOperationException)
            {
                return false; // a janela fechou
            }
        }
        return true;
    });

    private void ShowIcons(List<(Entry Entry, Bitmap Icon)> loaded, int size)
    {
        foreach (var (entry, icon) in loaded)
        {
            var spaced = new Bitmap(_icons.ImageSize.Width, size); // a sobra à direita afasta o nome
            using (icon)
            using (var canvas = Graphics.FromImage(spaced)) canvas.DrawImage(icon, 0, 0, size, size);
            _icons.Images.Add(spaced);
            entry.ImageIndex = _icons.Images.Count - 1;
        }
        foreach (ListViewItem item in _list.Items) item.ImageIndex = ((Entry)item.Tag!).ImageIndex;
    }

    /// <summary>
    /// Tirar um aplicativo leva junto as teclas que a pessoa arrumou no celular. Na lista, um clique em qualquer
    /// parte da linha desmarca, então vale perguntar.
    /// </summary>
    private bool ConfirmRemoval()
    {
        var kept = _entries.Where(entry => entry.IsChecked).Select(entry => entry.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var leaving = Allowed.All.Where(app => !kept.Contains(app.Target) && _runtime.Config.Current.ButtonsOf(app.Id).Any())
            .Select(app => app.Name).ToList();
        if (leaving.Count == 0) return true;

        var names = leaving.Count switch
        {
            1 => leaving[0],
            <= 3 => $"{string.Join(", ", leaving.SkipLast(1))} e {leaving[^1]}",
            _ => $"{leaving.Count} aplicativos",
        };
        return Question.Confirm(this, $"Tirar {names} do painel?",
            "As teclas somem do celular. Se foi sem querer, marque de novo em seguida, e elas voltam como estavam.", "Tirar");
    }

    private async Task SaveAsync()
    {
        if (!ConfirmRemoval()) return;
        Enabled = false;
        UseWaitCursor = true;
        try
        {
            // Quem já estava na lista mantém o ícone que tem.
            var known = Allowed.All.Select(app => app.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<Entry> chosen = [.. _entries.Where(entry => entry.IsChecked)];
            Allowed.Choose(await StaThread.Run(() => chosen.ConvertAll(entry => new AppChoice(
                entry.Name, entry.Target, known.Contains(entry.Target) ? null : AppIcons.ReadForPanel(entry.Target)))));
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Não deu para guardar a lista. Veja se o disco do PC está cheio e tente de novo.",
                "MeuDeck", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            Enabled = true;
            UseWaitCursor = false;
        }
    }

    private static Button CreateButton(string text) => new() { AutoSize = true, Margin = new Padding(0, 0, 6, 0), Padding = new Padding(10, 3, 10, 3), Text = text };

    private sealed class Entry(string name, string target)
    {
        public string Name => name;

        public string Target => target;

        public bool IsChecked { get; set; }

        public int ImageIndex { get; set; } = -1;
    }

    /// <summary>Lista em que um clique em qualquer parte da linha marca ou desmarca.</summary>
    private sealed class CheckList : ListView
    {
        private const int DoubleClickMessage = 0x0203;

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (HitTest(e.Location) is { Item: { } item, Location: not ListViewHitTestLocations.StateImage }) item.Checked = !item.Checked;
        }

        protected override void WndProc(ref Message m)
        {
            // O Windows também marca com dois cliques, o que desfaria o primeiro.
            if (m.Msg != DoubleClickMessage) base.WndProc(ref m);
        }
    }
}
