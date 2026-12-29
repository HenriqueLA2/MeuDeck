using System.Diagnostics;
using System.Globalization;
using MeuDeck.Core.Config;
using MeuDeck.Core.Network;
using MeuDeck.Core.Security;

namespace MeuDeck.App;

/// <summary>Janela para conectar um celular: QR code, PIN e o que falta resolver no PC.</summary>
internal sealed class ConnectForm : Form
{
    private const int TextWidth = 330;

    private readonly DeckController _controller;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly QrCodeView _qr = new() { Size = new Size(280, 280), Margin = new Padding(0, 0, 24, 8) };
    private readonly ComboBox _addresses = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280, Visible = false };
    private readonly Label _address = CreateText();
    private readonly LinkLabel _copyAddress = CreateLink("Copiar endereço");
    private readonly Label _pin = new()
    {
        AutoSize = true, Font = new Font("Segoe UI Semibold", 30f), Margin = new Padding(14, 0, 0, 0), UseMnemonic = false,
    };
    private readonly LinkLabel _renewPin = CreateLink("Gerar outro PIN");
    private readonly Label _status = CreateText();
    private readonly Button _fix = new() { AutoSize = true, Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 8, 0, 0), Visible = false };
    private readonly TableLayoutPanel _phones = CreateList();
    private readonly Label _lastPress = CreateText();
    private readonly Label _networksTitle = CreateHeading("Redes permitidas");
    private readonly TableLayoutPanel _networks = CreateList();

    public ConnectForm(DeckController controller, Icon icon)
    {
        _controller = controller;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        Icon = icon;
        MaximizeBox = false;
        Padding = new Padding(24);
        StartPosition = FormStartPosition.CenterScreen;
        Text = "MeuDeck";
        Controls.Add(CreateLayout());
        ResumeLayout(performLayout: true);

        _copyAddress.LinkClicked += (_, _) => SafeClipboard.TryCopy(CurrentUrl!);
        _renewPin.LinkClicked += (_, _) => _controller.Runtime.Pairing.RenewPin();
        _addresses.SelectedIndexChanged += (_, _) => RefreshView();
        _fix.Click += async (_, _) => await FixAsync();
        _timer.Tick += (_, _) =>
        {
            RefreshView();
            // Garantia para o caso de o Windows não avisar quando terminar de reconhecer a rede.
            if (_controller.Readiness is Readiness.NoNetwork or Readiness.UnknownNetwork) Task.Run(_controller.Runtime.Lan.Refresh);
        };
        // Sem isto o foco inicial seria "Gerar outro PIN", e um Enter distraído trocaria o PIN.
        Shown += (_, _) => ActiveControl = null;
        VisibleChanged += (_, _) =>
        {
            _timer.Enabled = Visible;
            RefreshView();
        };
    }

    private string? CurrentUrl =>
        SelectedAddress is { } address ? _controller.Runtime.UrlFor(address) : null;

    private LanAddress? SelectedAddress
    {
        get
        {
            var addresses = _controller.Runtime.Lan.AllowedAddresses;
            return _addresses.Visible && _addresses.SelectedIndex is var index and >= 0 && index < addresses.Count
                ? addresses[index]
                : addresses.FirstOrDefault();
        }
    }

    public void ShowLastPress(DeckButton button, PairedDevice device) =>
        _lastPress.Text = $"Último toque: {button.Name}, às {DateTime.Now:HH:mm:ss}, de {device.Name}.";

    public void RefreshView()
    {
        if (!Visible) return;
        var isReady = _controller.Readiness is Readiness.Ready;
        RefreshAddresses();

        var (color, text, fix) = Describe(_controller.Readiness);
        _status.ForeColor = color;
        _status.Text = text;
        _fix.Text = fix ?? "";
        _fix.Visible = fix is not null;

        _qr.Display(isReady ? CurrentUrl : null, "O código aparece aqui quando o PC estiver pronto.");
        _address.Text = isReady ? CurrentUrl : "";
        _copyAddress.Visible = isReady;

        var pin = _controller.Runtime.Pairing.Pin;
        _pin.Text = $"{pin[..3]} {pin[3..]}";
        ShowPhones();
        ShowNetworks();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }

    private (Color Color, string Text, string? Fix) Describe(Readiness readiness)
    {
        var locked = _controller.Runtime.Pairing.LockedFor;
        if (readiness == Readiness.Ready && locked > TimeSpan.Zero)
            return (Theme.Caution, $"Alguém errou o PIN várias vezes. Novas tentativas em {locked:m\\:ss}.", null);

        return readiness switch
        {
            Readiness.Starting => (ForeColor, "Iniciando…", null),
            Readiness.NoNetwork => (Theme.Caution, "O PC não está em nenhuma rede local. Conecte o Wi-Fi ou o cabo.", null),
            Readiness.UnknownNetwork => (Theme.Caution,
                "O Windows ainda está reconhecendo esta rede. Aguarde alguns segundos.", null),
            Readiness.NeedsNetworkPermission => (Theme.Caution,
                $"Usar o MeuDeck na rede \"{_controller.NetworkToAllow?.Name}\"? O celular só consegue conectar nas redes que você permitir.",
                "Permitir nesta rede"),
            Readiness.NeedsFirewall => (Theme.Caution,
                "Falta liberar o MeuDeck no firewall do Windows. A liberação vale só para aparelhos na mesma rede que o PC.",
                "Liberar no firewall"),
            Readiness.FirewallBlocksEverything => (Theme.Caution,
                "O firewall do Windows está bloqueando todas as conexões de entrada, até as permitidas. "
                + "Desmarque essa opção para o celular conseguir conectar.",
                "Abrir firewall do Windows"),
            Readiness.Failed => (Theme.Caution, $"{_controller.Problem} Use \"Copiar diagnóstico\" no menu da bandeja para pedir ajuda.", null),
            _ => (Theme.Success, "Pronto para conectar.", null),
        };
    }

    private async Task FixAsync()
    {
        if (_controller.Readiness == Readiness.FirewallBlocksEverything)
        {
            Process.Start(new ProcessStartInfo("windowsdefender://network") { UseShellExecute = true });
            return;
        }
        _fix.Enabled = false;
        try
        {
            await _controller.AllowAsync();
        }
        finally
        {
            _fix.Enabled = true;
            RefreshView();
        }
    }

    /// <summary>A lista só aparece quando o PC está em mais de uma rede.</summary>
    private void RefreshAddresses()
    {
        var names = _controller.Runtime.Lan.AllowedAddresses.Select(lan => $"{lan.AdapterName}: {lan.Address}").ToArray();
        _addresses.Visible = names.Length > 1 && _controller.Readiness == Readiness.Ready;
        if (_addresses.Items.Cast<string>().SequenceEqual(names)) return;

        _addresses.Items.Clear();
        _addresses.Items.AddRange(names);
        if (names.Length > 0) _addresses.SelectedIndex = 0;
    }

    private void ShowPhones()
    {
        var devices = _controller.Runtime.Devices;
        var connected = _controller.Runtime.Hub.Phones.Select(phone => phone.DeviceId).ToHashSet();
        ShowList(_phones, [.. devices.Devices.Select(device => connected.Contains(device.Id)
            ? new ListItem(device.Id, device.Name, "conectado agora", IsActive: true)
            : new ListItem(device.Id, device.Name, "visto em " + FormatDate(device.LastSeenAt), IsActive: false))], devices.Revoke);
    }

    private void ShowNetworks()
    {
        var networks = _controller.Runtime.Networks;
        var current = _controller.Runtime.Lan.AllowedAddresses.Select(address => address.Network!.Id).ToHashSet();
        ShowList(_networks, [.. networks.Allowed.Select(network => current.Contains(network.Id)
            ? new ListItem(network.Id, network.Name, "em uso", IsActive: true)
            : new ListItem(network.Id, network.Name, "", IsActive: false))], networks.Remove);
        _networks.Visible = _networksTitle.Visible = networks.Allowed.Count > 0;
    }

    private void ShowList(TableLayoutPanel list, IReadOnlyList<ListItem> items, Action<string> remove)
    {
        var signature = string.Join("|", items);
        if (Equals(list.Tag, signature)) return; // redesenhar a cada segundo tiraria o foco de quem usa o teclado
        list.Tag = signature;

        list.SuspendLayout();
        foreach (var old in list.Controls.Cast<Control>().ToList()) old.Dispose();
        list.RowCount = 0;
        // Estas linhas nascem depois do ajuste automático de escala, então as medidas são convertidas aqui.
        var cell = new Padding(0, LogicalToDeviceUnits(4), LogicalToDeviceUnits(16), LogicalToDeviceUnits(4));
        if (items.Count == 0) list.Controls.Add(Place(CreateText("Nenhum ainda.")), 0, list.RowCount++);
        foreach (var item in items)
        {
            var row = list.RowCount++;
            var situation = CreateText(item.Situation);
            if (item.IsActive) situation.ForeColor = Theme.Success;
            var link = CreateLink("Remover");
            link.AccessibleName = $"Remover {item.Name}";
            link.LinkClicked += (_, _) => remove(item.Id);
            list.Controls.Add(Place(CreateText(item.Name)), 0, row);
            list.Controls.Add(Place(situation), 1, row);
            list.Controls.Add(Place(link), 2, row);
        }
        list.ResumeLayout();

        Control Place(Control control)
        {
            control.Margin = cell;
            control.MaximumSize = new Size(LogicalToDeviceUnits(TextWidth), 0);
            return control;
        }
    }

    private static string FormatDate(DateTimeOffset date) =>
        date.ToLocalTime().ToString("dd/MM 'às' HH:mm", CultureInfo.InvariantCulture);

    private TableLayoutPanel CreateLayout()
    {
        var left = CreateColumn();
        left.Controls.AddRange([_qr, _addresses, _address, _copyAddress]);

        var right = CreateColumn();
        right.Controls.Add(new Label
        {
            AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), Margin = new Padding(0, 0, 0, 10), Text = "Conecte seu celular",
        });
        string[] steps =
        [
            "Deixe o celular no mesmo Wi-Fi do PC.",
            "Abra a câmera, aponte para o código e toque no link.",
            "O Chrome avisa que a conexão não é particular. Toque em Avançado e depois no link para continuar.",
            "Digite este PIN:",
        ];
        for (var i = 0; i < steps.Length; i++) right.Controls.Add(CreateText($"{i + 1}. {steps[i]}"));
        right.Controls.AddRange([_pin, _renewPin]);
        _renewPin.Margin = new Padding(20, 0, 0, 0);

        var bottom = CreateColumn();
        bottom.Margin = new Padding(0, 18, 0, 0);
        _status.MaximumSize = new Size(620, 0);
        _status.Font = new Font("Segoe UI Semibold", 10.5f);
        _lastPress.MaximumSize = new Size(620, 0);
        _lastPress.Margin = new Padding(0, 10, 0, 0);
        bottom.Controls.AddRange(
            [_status, _fix, CreateHeading("Celulares autorizados"), _phones, _lastPress, _networksTitle, _networks]);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
        layout.Controls.Add(left, 0, 0);
        layout.Controls.Add(right, 1, 0);
        layout.Controls.Add(bottom, 0, 1);
        layout.SetColumnSpan(bottom, 2);
        return layout;
    }

    private static FlowLayoutPanel CreateColumn() =>
        new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };

    private static TableLayoutPanel CreateList() => new() { AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 4, 0, 0) };

    private static Label CreateHeading(string text) => new()
    {
        AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(0, 16, 0, 0), Text = text,
    };

    private static Label CreateText(string text = "") => new()
    {
        AutoSize = true, MaximumSize = new Size(TextWidth, 0), Margin = new Padding(0, 0, 0, 8), Text = text, UseMnemonic = false,
    };

    private static LinkLabel CreateLink(string text) => new()
    {
        ActiveLinkColor = Theme.Link, AutoSize = true, LinkColor = Theme.Link, Margin = new Padding(0, 0, 0, 4), Text = text,
    };

    private sealed record ListItem(string Id, string Name, string Situation, bool IsActive);
}
