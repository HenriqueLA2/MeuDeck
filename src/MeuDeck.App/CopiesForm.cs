using MeuDeck.App.Platform;
using MeuDeck.Core;
using MeuDeck.Core.Config;
using MeuDeck.Core.Copies;

namespace MeuDeck.App;

/// <summary>Cópias de segurança: voltar a uma que o MeuDeck guardou sozinho, salvar em um arquivo ou abrir um.</summary>
internal sealed class CopiesForm : Form
{
    private const int ContentWidth = 490;
    private const int DateWidth = 150;
    /// <summary>Mais que isto não caberia na pergunta, e a pessoa aceitaria um programa sem ver.</summary>
    private const int MaxStrangers = 10;
    private const string Filter = $"Cópia do painel do MeuDeck (*{PanelCopy.Extension})|*{PanelCopy.Extension}";

    private readonly DeckRuntime _runtime;
    private readonly DesktopApps _desktop;
    private readonly ListView _list = new()
    {
        AccessibleName = "Cópias guardadas", FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None, HideSelection = false,
        MultiSelect = false, Margin = new Padding(0, 10, 0, 0), Size = new Size(ContentWidth, 210), View = View.Details,
    };
    private readonly Label _result = CreateText("Procurando as cópias");
    private readonly Button _restore = CreateButton("Restaurar");
    private readonly Button _save = CreateButton("Salvar em um arquivo");
    private readonly Button _open = CreateButton("Abrir um arquivo");

    private CopiesForm(DeckRuntime runtime, DesktopApps desktop, Icon icon)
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
        Text = "Cópias de segurança";

        var close = CreateButton("Fechar");
        close.DialogResult = DialogResult.Cancel;
        close.Margin = Padding.Empty;
        CancelButton = close;
        _list.Columns.Add("Quando");
        _list.Columns.Add("O que tinha");

        var buttons = new TableLayoutPanel
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right, AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 14, 0, 0),
        };
        buttons.ColumnStyles.Add(new ColumnStyle());
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // empurra Restaurar e Fechar para a direita
        foreach (var (column, button) in new[] { _save, _open, _restore, close }.Index()) buttons.Controls.Add(button, column, 0);

        var layout = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
        };
        layout.Controls.AddRange(
        [
            CreateText("Antes de uma mudança nas teclas, o MeuDeck guarda sozinho como o painel estava. Escolha uma cópia para voltar a ela."),
            _list, _result, buttons,
        ]);
        Controls.Add(layout);

        _restore.Enabled = false;
        _list.SelectedIndexChanged += (_, _) => _restore.Enabled = Selected is not null;
        // Depois do clique: uma pergunta aqui dentro travaria um leitor de tela até ser respondida.
        _restore.Click += (_, _) => BeginInvoke(RestoreSelected);
        _list.ItemActivate += (_, _) => BeginInvoke(RestoreSelected);
        _save.Click += (_, _) => BeginInvoke(SaveToFile);
        _open.Click += (_, _) => BeginInvoke(async () => await OpenFileAsync());
    }

    private PanelCopy? Selected => _list.SelectedItems is [ListViewItem { Tag: PanelCopy copy }] ? copy : null;

    public static void Open(DeckRuntime runtime, DesktopApps desktop, Icon icon) =>
        SingleDialog.Show(() => new CopiesForm(runtime, desktop, icon));

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _list.Columns[0].Width = LogicalToDeviceUnits(DateWidth);
        _list.Columns[1].Width = _list.ClientSize.Width - _list.Columns[0].Width - SystemInformation.VerticalScrollBarWidth;
        await ReadAsync();
    }

    private async Task ReadAsync(string? result = null)
    {
        var copies = await Task.Run(_runtime.Copies.ReadKept);
        if (IsDisposed) return;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var (_, copy) in copies) _list.Items.Add(new ListViewItem([FormatDate(copy.SavedAt), Summarize(copy)]) { Tag = copy });
        _list.EndUpdate();
        _restore.Enabled = false;
        _result.Text = result
            ?? (copies.Count == 0 ? "Nenhuma ainda. A primeira aparece quando você mudar ou excluir algo no celular." : "");
    }

    private void RestoreSelected()
    {
        if (Selected is not { } copy) return;
        if (Question.Confirm(this, $"Voltar ao painel de {FormatDate(copy.SavedAt).ToLowerInvariant()}?",
            $"{Summarize(copy)}. O painel de agora também fica guardado nesta lista.", "Restaurar")) Restore(copy);
    }

    private void SaveToFile()
    {
        using var dialog = new SaveFileDialog
        {
            FileName = $"Painel do MeuDeck {DateTime.Now:yyyy-MM-dd}{PanelCopy.Extension}", Filter = Filter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _runtime.Copies.TakeCopy().Write(dialog.FileName);
            _result.Text = $"Salvo em {Path.GetFileName(dialog.FileName)}. Para usar em outro PC, abra este arquivo nele.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Explain("Não deu para salvar neste lugar. Veja se há espaço no disco ou escolha outra pasta.");
        }
    }

    private async Task OpenFileAsync()
    {
        using var dialog = new OpenFileDialog { Filter = Filter, Title = "Abrir uma cópia do painel" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        PanelCopy copy;
        try
        {
            copy = PanelCopy.Read(dialog.FileName);
        }
        catch (DataFileException problem)
        {
            Explain(problem.Message);
            return;
        }

        var adapted = CopyAdapter.Adapt(copy, await ReadInstalledAsync(), _runtime.Apps.All, IsLocalProgram);
        if (adapted.Strangers.Count > MaxStrangers)
        {
            Explain($"Este arquivo traz {adapted.Strangers.Count} programas que não estão no Menu Iniciar. Adicione-os antes em Escolher aplicativos e abra o arquivo de novo.");
            return;
        }
        List<string> text = [$"{Summarize(copy)}, de {FormatDate(copy.SavedAt).ToLowerInvariant()}. O painel de agora também fica guardado nesta lista."];
        if (adapted.Missing.Count > 0)
            text.Add($"Não encontrei neste PC: {string.Join(", ", adapted.Missing)}. As teclas correspondentes ficam apagadas; no celular, dá para trocar a ação delas ou excluí-las.");
        if (adapted.Strangers.Count > 0)
        {
            text.Add("Estes programas não estão no Menu Iniciar. Só continue se foi você quem salvou este arquivo:"
                + string.Concat(adapted.Strangers.Select(app => Environment.NewLine + app.Target)));
        }
        if (Question.Confirm(this, "Trocar o painel pelo deste arquivo?", string.Join(Environment.NewLine + Environment.NewLine, text), "Restaurar"))
            Restore(adapted.Copy);
    }

    private async void Restore(PanelCopy copy)
    {
        try
        {
            _runtime.Restore(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Explain("Não deu para restaurar. Veja se o disco do PC está cheio.");
            return;
        }
        await ReadAsync("Pronto. O celular já mostra o painel restaurado.");
    }

    private async Task<IReadOnlyList<AppHere>> ReadInstalledAsync()
    {
        try
        {
            return [.. (await _desktop.ReadInstalledAsync()).Select(app => new AppHere(app.Name, app.Target))];
        }
        catch (Exception ex) when (WinApi.IsFailure(ex))
        {
            return []; // sem a lista, valem os que já estão permitidos e os que existem no mesmo lugar
        }
    }

    /// <summary>
    /// Só caminhos como "C:\...": procurar em outro computador da rede entregaria a ele a identificação desta conta
    /// do Windows.
    /// </summary>
    private static bool IsLocalProgram(string path) =>
        path is [_, ':', ..] && Path.IsPathFullyQualified(path) && File.Exists(path);

    private void Explain(string problem) => MessageBox.Show(this, problem, "MeuDeck", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static string Summarize(PanelCopy copy) => string.Join(", ",
        Count(copy.Panel.Pages.Count, "página", "páginas"),
        Count(copy.Panel.Pages.Sum(page => page.Buttons.Count), "tecla", "teclas"),
        Count(copy.Apps.Count, "aplicativo", "aplicativos"));

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    private static string FormatDate(DateTimeOffset date)
    {
        var local = date.LocalDateTime;
        var day = (DateTime.Today - local.Date).Days switch
        {
            0 => "Hoje",
            1 => "Ontem",
            _ => local.ToString(local.Year == DateTime.Today.Year ? "dd/MM" : "dd/MM/yyyy"),
        };
        return $"{day} às {local:HH:mm}";
    }

    private static Label CreateText(string text) => new()
    {
        AutoSize = true, Margin = new Padding(0, 8, 0, 0), MaximumSize = new Size(ContentWidth, 0), Text = text, UseMnemonic = false,
    };

    private static Button CreateButton(string text) => new() { AutoSize = true, Margin = new Padding(0, 0, 6, 0), Padding = new Padding(10, 3, 10, 3), Text = text };
}
