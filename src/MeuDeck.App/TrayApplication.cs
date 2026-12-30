using System.Diagnostics;
using MeuDeck.App.Platform;
using MeuDeck.Core;
using MeuDeck.Core.Actions;
using MeuDeck.Core.Obs;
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
    private readonly DeckController _controller;
    private readonly DesktopApps _desktop;
    private readonly ConnectForm _form;
    private readonly string _explainedTrayMark;
    private string? _knownProblem;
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
            Protector = new DpapiProtector(),
            DiscoverAddresses = WindowsNetworks.GetAddresses,
            Notifier = this,
            CreateSpotifyPlayer = loggers => new SpotifyPlayer(loggers),
            CreateDesktopApps = loggers => desktop = new DesktopApps(loggers.CreateLogger<DesktopApps>()),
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
        _tray.BalloonTipClicked += (_, _) => ShowForm();
        _form.VisibleChanged += (_, _) => ExplainTray();

        _controller.Changed += () => OnUiThread(RefreshAll);
        _controller.Runtime.Actions.Pressed += (button, _) => OnUiThread(() => _form.ShowLastPress(button));
        _controller.Runtime.Pairing.Paired += device => NotifyIfHidden(
            "Celular autorizado", $"{device.Name} agora controla este PC. Se não foi você, remova-o na janela do MeuDeck.");
        _controller.Runtime.Pairing.LockedOut += _ => NotifyIfHidden(
            "PIN errado várias vezes", "Alguém na sua rede tentou conectar um celular. As tentativas ficam suspensas por um tempo.");
        instance.OnShowRequested(() => OnUiThread(ShowForm));
        instance.OnCloseRequested(() => OnUiThread(ExitThread));

        if (showWindow) ShowForm();
        _ = _controller.ApplyAsync();
    }

    public void Notify(string title, string message) =>
        OnUiThread(() => _tray.ShowBalloonTip(3000, title, message, ToolTipIcon.Info));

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
            // Fora da thread da janela: o desligamento avisa os celulares e espera a resposta deles.
            Task.Run(() => _controller.DisposeAsync().AsTask()).Wait(ExitTime);
        }
        base.Dispose(disposing);
    }

    private ContextMenuStrip CreateMenu()
    {
        var open = new ToolStripMenuItem("Abrir o MeuDeck", null, (_, _) => ShowForm());
        open.Font = new Font(open.Font, FontStyle.Bold);
        _startup.Click += (_, _) => _form.SetStartup(!_startup.Checked);
        var menu = new ContextMenuStrip
        {
            Items =
            {
                open,
                _phonesInfo,
                new ToolStripSeparator(),
                new ToolStripMenuItem("Escolher aplicativos", null, (_, _) => AppsForm.Open(_controller.Runtime.Apps, _desktop, _icon)),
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
        menu.Opening += (_, _) => _startup.Checked = WindowsStartup.IsEnabled;
        return menu;
    }

    private void RefreshAll()
    {
        _form.RefreshView();
        var names = _controller.Runtime.Hub.Phones.Select(phone => phone.Name).Distinct().ToList();
        _phonesInfo.Text = names.Count switch
        {
            0 => "Nenhum celular conectado",
            1 => $"Conectado: {names[0]}",
            _ => $"{names.Count} celulares conectados",
        };
        _tray.Text = $"MeuDeck{Environment.NewLine}{_phonesInfo.Text}";

        // Com a janela fechada, uma falha ao ligar passaria despercebida.
        var problem = _controller.Readiness == Readiness.Failed ? _controller.Problem : null;
        if (problem is not null && problem != _knownProblem) NotifyIfHidden("O MeuDeck não ligou", problem);
        _knownProblem = problem;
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
        Notify("O MeuDeck continua aberto", "Ele fica no ícone ao lado do relógio. Para fechar, use o menu do ícone.");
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
