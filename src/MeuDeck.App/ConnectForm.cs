using System.Diagnostics;
using System.Globalization;
using MeuDeck.App.Platform;
using MeuDeck.Core.Config;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Security;
using MeuDeck.Core.Updates;

namespace MeuDeck.App;

/// <summary>Janela principal: conectar um celular, o que falta resolver no PC e as poucas opções do app.</summary>
internal sealed class ConnectForm : Form
{
    private const int TextWidth = 330;
    private const int StepWidth = 370;
    private const int NameWidth = 170;
    private const int CodeSize = 244;
    private const int ListHeight = 106;

    private readonly DeckController _controller;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly QrCodeView _qr = new() { Size = new Size(CodeSize, CodeSize), Margin = new Padding(3, 0, 24, 8) };
    private readonly ComboBox _addresses = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = CodeSize, Visible = false };
    private readonly Label _title = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), Margin = new Padding(0, 0, 0, 10) };
    private readonly Label _address = CreateText();
    private readonly LinkLabel _copyAddress = CreateLink("Copiar endereço");
    private readonly Label _pin = new()
    {
        AutoSize = true, Font = new Font("Segoe UI Semibold", 30f), UseMnemonic = false,
    };
    private readonly LinkLabel _renewPin = CreateLink("Gerar outro PIN");
    private readonly Label _status = CreateText();
    private readonly Button _fix = new() { AutoSize = true, Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 8, 0, 0), Visible = false };
    private readonly TableLayoutPanel _phones = CreateList();
    private readonly Label _lastPress = CreateText();
    private readonly Label _apps = CreateText();
    private readonly LinkLabel _chooseApps = CreateLink("Escolher aplicativos");
    private readonly Label _obsTitle = CreateHeading("OBS Studio");
    private readonly Label _obs = CreateText();
    private readonly LinkLabel _configureObs = CreateLink("Configurar OBS");
    private readonly Label _networksTitle = CreateHeading("Redes permitidas");
    private readonly TableLayoutPanel _networks = CreateList();
    private readonly LinkLabel _copies = CreateLink("Cópias de segurança");
    private readonly CheckBox _startup = new() { AutoSize = true, Margin = new Padding(4, 0, 16, 0), Text = "Iniciar com o Windows" };
    private readonly CheckBox _checkUpdates = new() { AutoSize = true, Margin = Padding.Empty, Text = "Avisar quando sair versão nova" };
    private readonly LinkLabel _update = CreateLink("");

    public ConnectForm(DeckController controller, DesktopApps desktop, Icon icon)
    {
        _controller = controller;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScroll = true;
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
        // Depois do clique: abrir aqui dentro travaria um leitor de tela até a outra janela fechar.
        _chooseApps.LinkClicked += (_, _) => BeginInvoke(() => AppsForm.Open(_controller.Runtime, desktop, icon));
        _configureObs.LinkClicked += (_, _) => BeginInvoke(() => ObsForm.Open(_controller.Runtime.ObsConfiguration, icon));
        _addresses.SelectedIndexChanged += (_, _) => RefreshView();
        _copies.LinkClicked += (_, _) => BeginInvoke(() => CopiesForm.Open(_controller.Runtime, desktop, icon));
        _update.LinkClicked += (_, _) => WebPage.Open(Updates.Available?.Page ?? UpdateChecker.ReleasesPage);
        // E não no clique: um leitor de tela marca a caixa sem clicar nela.
        _startup.CheckedChanged += (_, _) => SetStartup(_startup.Checked);
        _checkUpdates.CheckedChanged += (_, _) => Updates.IsEnabled = _checkUpdates.Checked;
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
            if (Visible) _ = _controller.ApplyAsync(); // o firewall pode ter mudado enquanto a janela estava fechada
        };
    }

    private UpdateChecker Updates => _controller.Runtime.Updates!;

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

    /// <summary>Liga ou desliga a abertura junto com o Windows.</summary>
    public void SetStartup(bool enabled)
    {
        if (enabled == WindowsStartup.IsEnabled) return;
        if (!WindowsStartup.TrySet(enabled))
            MessageBox.Show("O Windows não deixou mudar esta opção neste PC.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        RefreshView();
    }

    public void ShowLastPress(DeckButton button)
    {
        _lastPress.Text = $"Último toque: {button.Name}, às {DateTime.Now:HH:mm:ss}.";
        _lastPress.Visible = true;
    }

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

        var pin = _controller.Runtime.Pairing.Pin;
        _pin.Text = $"{pin[..3]} {pin[3..]}";
        // O código leva o PIN, que já está escrito ao lado dele: quem o lê entra sem digitar nada.
        _qr.Display(isReady ? $"{CurrentUrl}/#{pin}" : null, "O código aparece aqui quando o PC estiver pronto.");
        _address.Text = isReady ? CurrentUrl : "";
        _copyAddress.Visible = isReady;
        ShowPhones();
        ShowApps();
        ShowObs();
        ShowNetworks();
        _startup.Checked = WindowsStartup.IsEnabled; // também muda pelas Configurações do Windows
        _checkUpdates.Checked = Updates.IsEnabled;
        _update.Text = Updates.Available is { } version ? $"Baixar a versão {version.Name}" : "";
        MaximumSize = Screen.FromControl(this).WorkingArea.Size; // com a tela muito ampliada, o conteúdo rola
    }

    /// <summary>A janela cresce quando chega um celular ou uma rede, mas sem passar da borda da tela.</summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (!IsHandleCreated || WindowState != FormWindowState.Normal) return;
        var area = Screen.FromControl(this).WorkingArea;
        Location = new Point(
            Math.Max(area.Left, Math.Min(Left, area.Right - Width)), Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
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
            _ when FindLostPhones() is { Count: > 0 } lost => (Theme.Caution,
                $"O endereço deste PC mudou. {(lost.Count == 1 ? $"O celular {lost[0].Name} precisa" : "Os celulares da lista precisam")} "
                + "ler o código de novo.", null),
            _ => (Theme.Success, "Pronto para conectar.", null),
        };
    }

    private List<PairedDevice> FindLostPhones() => [.. _controller.Runtime.Devices.Devices.Where(_controller.Runtime.Routes.IsLost)];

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
        var lost = FindLostPhones().Select(device => device.Id).ToHashSet();
        var items = devices.Devices
            .OrderByDescending(device => connected.Contains(device.Id)).ThenByDescending(device => device.LastSeenAt)
            .Select(device => connected.Contains(device.Id) ? new ListItem(device.Id, device.Name, "conectado agora", IsActive: true)
                : lost.Contains(device.Id) ? new ListItem(device.Id, device.Name, "precisa ler o código", IsActive: false)
                : new ListItem(device.Id, device.Name, "visto em " + FormatDate(device.LastSeenAt), IsActive: false))
            .ToList();
        ShowList(_phones, items, "o celular",
            "Ele deixa de controlar este PC na hora, e o PIN muda. Para voltar, precisa ler o código novo ou digitar o PIN novo. Os outros celulares continuam.",
            _controller.Runtime.Pairing.Remove);
        _title.Text = items.Count == 0 ? "Conecte seu celular" : "Conectar outro celular";
    }

    private void ShowApps() => _apps.Text = _controller.Runtime.Apps.All.Count switch
    {
        0 => "Nenhum no painel ainda.",
        1 => "1 no painel.",
        var count => $"{count} no painel.",
    };

    /// <summary>Quem não usa o OBS não precisa ver nada sobre ele.</summary>
    private void ShowObs()
    {
        var state = _controller.Runtime.Obs.State;
        (_obs.ForeColor, _obs.Text) = state.Status switch
        {
            ObsStatus.Connected => (Theme.Success, $"Conectado. No ar: {state.ActiveScene}."),
            ObsStatus.Closed => (ForeColor, "Fechado. O MeuDeck conecta sozinho quando você abrir."),
            ObsStatus.ServerDisabled => (Theme.Caution,
                "Falta ligar o servidor do OBS. Nele, abra Ferramentas, Configurações do servidor WebSocket, "
                + "marque \"Ativar servidor WebSocket\" e clique em OK."),
            ObsStatus.WrongPassword => (Theme.Caution, "O OBS recusou a senha. Confira em \"Configurar OBS\"."),
            _ => (ForeColor, ""),
        };
        _obsTitle.Visible = _obs.Visible = _configureObs.Visible = state.Status != ObsStatus.NotFound;
    }

    private void ShowNetworks()
    {
        var networks = _controller.Runtime.Networks;
        var current = _controller.Runtime.Lan.AllowedAddresses.Select(address => address.Network!.Id).ToHashSet();
        ShowList(_networks, [.. networks.Allowed.Select(network => current.Contains(network.Id)
            ? new ListItem(network.Id, network.Name, "em uso", IsActive: true)
            : new ListItem(network.Id, network.Name, "", IsActive: false))],
            "a rede", "Nela, o celular não vai mais conseguir conectar. Dá para permitir de novo depois.", networks.Remove);
        _networks.Visible = _networksTitle.Visible = networks.Allowed.Count > 0;
    }

    /// <param name="kind">O que são os itens, com o artigo, para a pergunta antes de remover.</param>
    /// <param name="consequence">O que acontece ao remover.</param>
    private void ShowList(
        TableLayoutPanel list, IReadOnlyList<ListItem> items, string kind, string consequence, Action<string> remove)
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
            link.LinkClicked += (_, _) => BeginInvoke(() =>
            {
                if (Question.Confirm(this, $"Remover {kind} {item.Name}?", consequence, "Remover")) remove(item.Id);
            });
            list.Controls.Add(Place(CreateText(item.Name), NameWidth), 0, row);
            list.Controls.Add(Place(situation), 1, row);
            list.Controls.Add(Place(link), 2, row);
        }
        // Uma lista comprida rola, em vez de esticar a janela para fora da tela.
        var limit = LogicalToDeviceUnits(ListHeight);
        var isLong = list.GetPreferredSize(Size.Empty).Height > limit;
        list.Padding = new Padding(0, 0, isLong ? SystemInformation.VerticalScrollBarWidth : 0, 0);
        list.MaximumSize = new Size(0, limit);
        list.AutoScroll = isLong;
        list.ResumeLayout();

        Control Place(Control control, int width = TextWidth)
        {
            control.Margin = cell;
            control.MaximumSize = new Size(LogicalToDeviceUnits(width), 0);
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
        right.Controls.Add(_title);
        string[] steps =
        [
            "Deixe o celular no mesmo Wi-Fi do PC.",
            "Abra a câmera, aponte para o código e toque no link.",
            "O Chrome avisa que a conexão não é particular. Toque em Avançadas e depois no link para continuar.",
        ];
        for (var i = 0; i < steps.Length; i++) right.Controls.Add(CreateText($"{i + 1}. {steps[i]}", StepWidth));
        var pinTitle = CreateText("O código já leva o PIN. Se o celular pedir, é este:", StepWidth);
        pinTitle.Margin = new Padding(0, 10, 0, 0);
        right.Controls.AddRange([pinTitle, _pin, _renewPin]);
        _pin.Margin = Padding.Empty;
        _renewPin.Margin = new Padding(6, 0, 0, 0);

        var status = CreateColumn();
        status.Margin = new Padding(0, 14, 0, 0);
        _status.MaximumSize = new Size(650, 0);
        _status.Font = new Font("Segoe UI Semibold", 10.5f);
        status.Controls.AddRange([_status, _fix]);

        // Lado a lado, para a janela caber também em notebooks com a tela ampliada.
        var phones = CreateColumn();
        phones.Margin = new Padding(0, 0, 24, 0);
        _lastPress.Margin = new Padding(0, 10, 0, 0);
        _lastPress.Visible = false; // até o primeiro toque, seria uma linha em branco
        phones.Controls.AddRange(
        [
            CreateHeading("Celulares autorizados"), _phones, _lastPress,
            CreateHeading("Aplicativos"), CreateRow(_apps, _chooseApps),
            CreateHeading("Teclas"), CreateRow(CreateText("Para organizar, segure uma no celular."), _copies),
        ]);
        var others = CreateColumn();
        _obs.Margin = new Padding(0, 8, 0, 4);
        _obs.MaximumSize = new Size(290, 0);
        others.Controls.AddRange([_obsTitle, _obs, _configureObs, _networksTitle, _networks]);
        var details = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        details.Controls.Add(phones, 0, 0);
        details.Controls.Add(others, 1, 0);

        var version = CreateText($"MeuDeck {Application.ProductVersion.Split('+')[0]}");
        version.Anchor = AnchorStyles.Right;
        version.ForeColor = SystemColors.GrayText;
        version.Margin = Padding.Empty;
        var footer = new TableLayoutPanel
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right, AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 18, 0, 0),
        };
        footer.ColumnStyles.Add(new ColumnStyle());
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // empurra a versão para a direita
        _update.Anchor = AnchorStyles.Right;
        _update.Margin = new Padding(16, 0, 12, 0);
        footer.Controls.Add(_startup, 0, 0);
        footer.Controls.Add(_checkUpdates, 1, 0);
        footer.Controls.Add(_update, 2, 0);
        footer.Controls.Add(version, 3, 0);

        // Sem encaixar nas bordas: é o que deixa a janela rolar quando não cabe na tela.
        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Location = new Point(Padding.Left, Padding.Top) };
        layout.Controls.Add(left, 0, 0);
        layout.Controls.Add(right, 1, 0);
        foreach (var (row, part) in new Control[] { status, details, footer }.Index())
        {
            layout.Controls.Add(part, 0, row + 1);
            layout.SetColumnSpan(part, 2);
        }
        return layout;
    }

    private static FlowLayoutPanel CreateColumn() =>
        new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };

    /// <summary>Um texto e o link dele na mesma linha, para poupar altura.</summary>
    private static FlowLayoutPanel CreateRow(Label text, LinkLabel link)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0), WrapContents = false };
        text.Margin = new Padding(0, 0, 14, 0);
        row.Controls.AddRange([text, link]);
        return row;
    }

    private static TableLayoutPanel CreateList() => new() { AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 4, 0, 0) };

    private static Label CreateHeading(string text) => new()
    {
        AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(0, 16, 0, 0), Text = text,
    };

    private static Label CreateText(string text = "", int width = TextWidth) => new()
    {
        AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 8), Text = text, UseMnemonic = false,
    };

    private static LinkLabel CreateLink(string text) => new()
    {
        ActiveLinkColor = Theme.Link, AutoSize = true, LinkColor = Theme.Link, Margin = new Padding(0, 0, 0, 4), Text = text,
    };

    private sealed record ListItem(string Id, string Name, string Situation, bool IsActive);
}
