using MeuDeck.Core.Obs;

namespace MeuDeck.App;

/// <summary>Escolha entre ler a configuração do OBS deste PC ou digitar a porta e a senha.</summary>
internal sealed class ObsForm : Form
{
    private const int DefaultPort = 4455;
    private const int TextWidth = 380;

    private readonly RadioButton _automatic = new() { AutoSize = true, Text = "Ler a configuração do OBS deste PC (recomendado)" };
    private readonly RadioButton _manual = new() { AutoSize = true, Text = "Digitar a porta e a senha" };
    private readonly NumericUpDown _port = new() { AccessibleName = "Porta", Minimum = 1, Maximum = ushort.MaxValue, Width = 90 };
    private readonly TextBox _password = new() { AccessibleName = "Senha", UseSystemPasswordChar = true, Width = 220 };

    private ObsForm(ObsSettings.Ready? manual, Icon icon)
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        Icon = icon;
        MaximizeBox = MinimizeBox = false;
        Padding = new Padding(20);
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Configurar OBS";

        _manual.Checked = manual is not null;
        _automatic.Checked = manual is null;
        _port.Value = manual?.Port ?? DefaultPort;
        _password.Text = manual?.Password ?? "";
        _manual.CheckedChanged += (_, _) => _port.Enabled = _password.Enabled = _manual.Checked;
        _port.Enabled = _password.Enabled = _manual.Checked;

        var fields = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(18, 4, 0, 4) };
        fields.Controls.Add(CreateText("Porta"), 0, 0);
        fields.Controls.Add(_port, 1, 0);
        fields.Controls.Add(CreateText("Senha"), 0, 1);
        fields.Controls.Add(_password, 1, 1);
        fields.Controls.Add(CreateText(
            "No OBS, os dois aparecem em Ferramentas, Configurações do servidor WebSocket, Mostrar Informações de Conexão."), 0, 2);
        fields.SetColumnSpan(fields.GetControlFromPosition(0, 2)!, 2);

        var save = new Button { AutoSize = true, DialogResult = DialogResult.OK, Padding = new Padding(10, 3, 10, 3), Text = "Salvar" };
        var cancel = new Button { AutoSize = true, DialogResult = DialogResult.Cancel, Padding = new Padding(10, 3, 10, 3), Text = "Cancelar" };
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([save, cancel]);
        (AcceptButton, CancelButton) = (save, cancel);

        var layout = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
        };
        layout.Controls.AddRange([_automatic, _manual, fields, buttons]);
        Controls.Add(layout);
    }

    public static void Edit(ObsConfiguration configuration, Icon icon)
    {
        // O menu da bandeja continua funcionando com esta janela aberta.
        if (Application.OpenForms.OfType<ObsForm>().FirstOrDefault() is { } open)
        {
            open.Activate();
            return;
        }
        using var form = new ObsForm(configuration.Manual, icon);
        if (form.ShowDialog() != DialogResult.OK) return;
        configuration.SetManual(form._manual.Checked
            ? new ObsSettings.Ready((int)form._port.Value, form._password.Text.Length > 0 ? form._password.Text : null)
            : null);
    }

    private static Label CreateText(string text) => new()
    {
        AutoSize = true, Margin = new Padding(0, 6, 12, 6), MaximumSize = new Size(TextWidth, 0), Text = text,
    };
}
