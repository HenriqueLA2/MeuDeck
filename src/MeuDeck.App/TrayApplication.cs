using System.Diagnostics;
using MeuDeck.App.Platform;
using MeuDeck.Core;
using MeuDeck.Core.Actions;
using MeuDeck.Core.Obs;
using MeuDeck.Core.Updates;
using Microsoft.Extensions.Logging;

namespace MeuDeck.App;

/// <summary>O MeuDeck enquanto roda: ícone na bandeja, menu e a janela de conexão.</summary>
internal sealed class TrayApplication : ApplicationContext, IDesktopNotifier
{
    private static readonly TimeSpan ExitTime = TimeSpan.FromSeconds(5);

    private readonly Icon _icon;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _phonesInfo = new() { Enabled = false };
    private readonly ToolStripMenuItem _startup = new("Iniciar com o Windows");
    private readonly ToolStripMenuItem _update = new() { Visible = false };
    private readonly DeckController _controller;
    private readonly DesktopApps _desktop;
    private readonly ConnectForm _form;
    private readonly string _explainedTrayMark;
    /// <summary>O que já foi avisado, para não repetir enquanto a situação não mudar.</summary>
    private string? _knownProblem;
    /// <summary>O que fazer se clicarem no aviso que está na tela.</summary>
    private Action? _onNoticeClick;
    private bool _isShutDown;
    private bool _disposed;

    /// <param name="showWindow">Falso quando o Windows abre o app sozinho: ele vai direto para a bandeja.</param>
    public TrayApplication(SingleInstance instance, string dataFolder, bool showWindow)
    {
        _explainedTrayMark = Path.Combine(dataFolder, "tray-explained");
        using (var stream = typeof(TrayApplication).Assembly.GetManifestResourceStream("MeuDeck.ico")!) _icon = new Icon(stream);
        DesktopApps desktop = null!;
        _controller = new DeckController(new DeckRuntime(new DeckRuntimeOptions
        {
            DataFolder = dataFolder,
            AppVersion = Version.Parse(Application.ProductVersion.Split('+')[0]),
            Protector = new DpapiProtector(),
            DiscoverAddresses = WindowsNetworks.GetAddresses,
            Notifier = this,
            CreateDesktopApps = loggers => desktop = new DesktopApps(loggers.CreateLogger<DesktopApps>()),
            CreateMediaPlayer = loggers => new MediaPlayer(desktop, loggers),
            ReadObsSettings = () => ObsSettings.Read(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio")),
        }));
        _desktop = desktop;
        _form = new ConnectForm(_controller, _desktop, _icon);
        _ = _form.Handle; // cria a janela agora, para os avisos de outras threads terem a quem se dirigir

        _tray = new NotifyIcon
        {
            ContextMenuStrip = CreateMenu(),
            Icon = new Icon(_icon, SystemInformation.SmallIconSize),
            Text = "MeuDeck",
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowForm();
        };
        _tray.BalloonTipClicked += (_, _) => (_onNoticeClick ?? ShowForm)();
        _form.VisibleChanged += (_, _) => ExplainTray();
        _form.FormClosed += (_, e) =>
        {
            // Ao desligar o PC ou encerrar a sessão, o Windows mata o app logo depois deste aviso.
            if (e.CloseReason == CloseReason.UserClosing) return;
            Shutdown();
            ExitThread();
        };

        _controller.Changed += () => OnUiThread(RefreshAll);
        _controller.Runtime.Actions.Pressed += (button, _) => OnUiThread(() => _form.ShowLastPress(button));
        _controller.Runtime.Pairing.Paired += device => NotifyIfHidden(
            "Celular autorizado", $"{device.Name} agora controla este PC. Se não foi você, remova-o na janela do MeuDeck.");
        _controller.Runtime.Pairing.LockedOut += _ => NotifyIfHidden(
            "PIN errado várias vezes", "Alguém na sua rede tentou conectar um celular. As tentativas ficam suspensas por um tempo.");
        _controller.Runtime.Updates!.Found += version => Notify(
            $"Saiu o MeuDeck {version.Name}", "Clique aqui para ver o que mudou e baixar.", () => WebPage.Open(version.Page));
        _controller.PhonesLost += lost => NotifyIfHidden(
            "O endereço do PC mudou",
            $"{(lost.Count == 1 ? $"O celular {lost[0].Name} precisa" : "Os celulares precisam")} ler o QR code de novo. Clique aqui para ver o código.");
        instance.OnShowRequested(() => OnUiThread(ShowForm));
        instance.OnCloseRequested(() => OnUiThread(ExitThread));

        if (showWindow) ShowForm();
        _ = _controller.ApplyAsync();
        if (_controller.Runtime.OpeningProblems is { Count: > 0 } problems) Notify("O MeuDeck abriu com um problema", string.Join(" ", problems));
    }

    public void Notify(string title, string message) => Notify(title, message, onClick: null);

    /// <param name="onClick">O que o clique faz. Sem isto, ele abre a janela.</param>
    private void Notify(string title, string message, Action? onClick) => OnUiThread(() =>
    {
        _onNoticeClick = onClick;
        _tray.ShowBalloonTip(3000, title, message, ToolTipIcon.Info);
    });

    /// <summary>Com a janela aberta, a própria janela já mostra o que aconteceu.</summary>
    private void NotifyIfHidden(string title, string message) => OnUiThread(() =>
    {
        if (!_form.Visible) Notify(title, message);
    });

    protected override void Dispose(bool disposing)
    {
        // O WinForms já descarta este objeto ao sair do laço de mensagens, antes do "using" de Main.
        if (disposing && !_disposed)
        {
            _disposed = true;
            _tray.Visible = false;
            _tray.Dispose();
            _form.Dispose();
            _icon.Dispose();
            Shutdown();
        }
        base.Dispose(disposing);
    }

    /// <summary>Fora da thread da janela: o desligamento avisa os celulares e espera a resposta deles.</summary>
    private void Shutdown()
    {
        if (_isShutDown) return;
        _isShutDown = true;
        Task.Run(() => _controller.DisposeAsync().AsTask()).Wait(ExitTime);
    }

    private ContextMenuStrip CreateMenu()
    {
        var open = new ToolStripMenuItem("Abrir o MeuDeck", null, (_, _) => ShowForm());
        open.Font = new Font(open.Font, FontStyle.Bold);
        _startup.Click += (_, _) => _form.SetStartup(!_startup.Checked);
        _update.Click += (_, _) => WebPage.Open(_controller.Runtime.Updates!.Available?.Page ?? UpdateChecker.ReleasesPage);
        var menu = new ContextMenuStrip
        {
            Items =
            {
                open,
                _phonesInfo,
                _update,
                new ToolStripSeparator(),
                new ToolStripMenuItem("Escolher aplicativos", null, (_, _) => AppsForm.Open(_controller.Runtime, _desktop, _icon)),
                new ToolStripMenuItem("Cópias de segurança", null, (_, _) => CopiesForm.Open(_controller.Runtime, _desktop, _icon)),
                new ToolStripMenuItem("Configurar OBS", null, (_, _) => ObsForm.Open(_controller.Runtime.ObsConfiguration, _icon)),
                _startup,
                new ToolStripSeparator(),
                new ToolStripMenuItem("Copiar diagnóstico", null, (_, _) => CopyDiagnostics()),
                new ToolStripMenuItem("Salvar certificado para o celular", null, (_, _) => SaveCertificate()),
                new ToolStripMenuItem("Abrir pasta de dados", null, (_, _) => OpenDataFolder()),
                new ToolStripSeparator(),
                new ToolStripMenuItem("Sair", null, (_, _) => ExitThread()),
            },
        };
        menu.Opening += (_, _) =>
        {
            _startup.Checked = WindowsStartup.IsEnabled;
            var version = _controller.Runtime.Updates!.Available;
            _update.Visible = version is not null;
            _update.Text = $"Baixar o MeuDeck {version?.Name}";
        };
        return menu;
    }

    private void RefreshAll()
    {
        _form.RefreshView();
        _phonesInfo.Text = Describe(_controller.Readiness);
        _tray.Text = $"MeuDeck{Environment.NewLine}{_phonesInfo.Text}";
        WarnIfStopped();
    }

    /// <summary>A situação em poucas palavras, para o menu e para a dica do ícone.</summary>
    private string Describe(Readiness readiness)
    {
        var names = _controller.Runtime.Hub.Phones.Select(phone => phone.Name).Distinct().ToList();
        return readiness switch
        {
            Readiness.Starting => "Iniciando",
            Readiness.Failed => "Parado: o servidor não ligou",
            Readiness.NoNetwork => "Parado: o PC está sem rede",
            Readiness.UnknownNetwork => "Aguardando o Windows reconhecer a rede",
            Readiness.NeedsNetworkPermission => "Parado: rede ainda não permitida",
            Readiness.NeedsFirewall or Readiness.FirewallBlocksEverything => "Parado: bloqueado pelo firewall",
            _ => names.Count switch
            {
                0 => "Nenhum celular conectado",
                1 => $"Conectado: {names[0]}",
                _ => $"{names.Count} celulares conectados",
            },
        };
    }

    /// <summary>
    /// Com a janela fechada, o PC pareceria normal enquanto o celular só diz que não o encontrou. Quem ainda não tem
    /// nenhum celular não precisa saber disso agora.
    /// </summary>
    private void WarnIfStopped()
    {
        var readiness = _controller.Readiness;
        var problem = readiness switch
        {
            Readiness.Failed => _controller.Problem,
            Readiness.NeedsNetworkPermission or Readiness.NeedsFirewall or Readiness.FirewallBlocksEverything => readiness.ToString(),
            _ => null,
        };
        if (problem == _knownProblem) return;
        _knownProblem = problem;
        if (problem is null || _form.Visible) return;

        var hasPhones = _controller.Runtime.Devices.Devices.Count > 0;
        if (readiness == Readiness.Failed) Notify("O MeuDeck não ligou", problem);
        else if (!hasPhones) return;
        else if (readiness != Readiness.NeedsNetworkPermission)
            Notify("O celular não consegue conectar", "O firewall do Windows está bloqueando o MeuDeck. Clique aqui para resolver.");
        else if (_controller.NetworkToAllow is { } network && _controller.Runtime.Networks.ShouldAskAbout(network))
            Notify("O MeuDeck está parado nesta rede", $"Quer usar o painel também na rede \"{network.Name}\"? Clique aqui para permitir.");
    }

    private void ShowForm()
    {
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
        RefreshAll();
    }

    /// <summary>Na primeira vez que a janela fecha, conta que o app continua rodando.</summary>
    private void ExplainTray()
    {
        if (_form.Visible || File.Exists(_explainedTrayMark)) return;
        try
        {
            File.Create(_explainedTrayMark).Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem a marca, a explicação só aparece de novo na próxima vez.
        }
        Notify(
            "O MeuDeck continua aberto",
            "O ícone dele fica ao lado do relógio, às vezes atrás da setinha. Para fechar de vez, use o menu do ícone.");
    }

    private void CopyDiagnostics()
    {
        if (SafeClipboard.TryCopy(Diagnostics.Describe(_controller)))
            Notify("Diagnóstico copiado", "Cole onde você pediu ajuda. Ele não inclui o PIN nem suas chaves.");
        else
            Notify("Não deu para copiar", "Outro programa está usando a área de transferência. Tente de novo.");
    }

    private void SaveCertificate()
    {
        if (_controller.Readiness == Readiness.Failed)
        {
            Notify("Certificado indisponível", _controller.Problem!);
            return;
        }
        using var dialog = new SaveFileDialog { FileName = "MeuDeck.crt", Filter = "Certificado (*.crt)|*.crt" };
        if (dialog.ShowDialog() == DialogResult.OK)
            File.WriteAllBytes(dialog.FileName, _controller.Runtime.Certificates.AuthorityFile);
    }

    private void OpenDataFolder() =>
        Process.Start(new ProcessStartInfo(_controller.Runtime.DataFolder) { UseShellExecute = true });

    private void OnUiThread(Action action)
    {
        try
        {
            _form.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // A janela já foi destruída porque o app está fechando.
        }
    }
}
