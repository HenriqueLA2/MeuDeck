using System.ComponentModel;
using System.Diagnostics;
using MeuDeck.Core.Apps;
using Microsoft.Extensions.Logging;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace MeuDeck.App.Platform;

/// <summary>Abre os aplicativos permitidos ou traz para a frente a janela dos que já estão abertos.</summary>
internal sealed class DesktopApps(ILogger logger) : IDesktopApps
{
    private const int Cancelled = 1223;
    private const int FileNotFound = 2;
    private const int PathNotFound = 3;

    /// <summary>Quanto esperar o Windows antes de responder ao celular.</summary>
    private static readonly TimeSpan LaunchPatience = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan WindowPatience = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>Muitos aplicativos se trazem para a frente sozinhos, logo depois de a janela aparecer.</summary>
    private static readonly TimeSpan SelfActivationTime = TimeSpan.FromMilliseconds(400);

    private readonly Lock _gate = new();
    private Catalog? _catalog;
    private CancellationTokenSource _following = new();

    /// <summary>Lê de novo o Menu Iniciar. Demora perto de um segundo.</summary>
    public async Task<IReadOnlyList<InstalledApp>> ReadInstalledAsync() => (await ReadCatalogAsync()).Apps;

    /// <summary>Procura um aplicativo no Menu Iniciar. Se ele não estava lá antes, olha de novo.</summary>
    public async Task<InstalledApp?> FindInstalledAsync(Func<InstalledApp, bool> isWanted) =>
        _catalog?.Apps.FirstOrDefault(isWanted) ?? (await ReadCatalogAsync()).Apps.FirstOrDefault(isWanted);

    public async Task<AppOpening> OpenAsync(AllowedApp app, CancellationToken cancellation)
    {
        var following = StopFollowing();
        if (FindWindow(app) is { } window)
        {
            var isInFront = await Foreground.BringAsync(window);
            logger.LogInformation("{Aplicativo}: já aberto, {Resultado}.", app.Name, isInFront ? "veio para a frente" : "mas ficou atrás");
            return isInFront ? AppOpening.BroughtToFront : AppOpening.StuckBehind;
        }

        var before = Foreground.Current;
        Foreground.Claim();
        // Um aplicativo que já roda escondido na bandeja recebe o pedido e mostra a própria janela.
        PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
        var result = await LaunchAsync(app);
        logger.LogInformation("{Aplicativo}: {Resultado}.", app.Name, result switch
        {
            AppOpening.Opened => "aberto",
            AppOpening.NeedsConfirmation => "esperando uma confirmação no PC",
            AppOpening.NotFound => "não encontrado",
            AppOpening.Cancelled => "recusado no PC",
            _ => "não abriu",
        });
        if (result is AppOpening.Opened or AppOpening.NeedsConfirmation) _ = BringWhenReadyAsync(app, before, following);
        return result;
    }

    public IReadOnlySet<string> FindOpen(IReadOnlyList<AllowedApp> apps)
    {
        var catalog = GetCatalog();
        List<WindowOwner> owners = [.. OpenWindows.Read().Select(window => window.Owner)];
        return apps.Where(app => catalog.Matcher.Find(catalog.IdentityOf(app), owners) is not null).Select(app => app.Id).ToHashSet();
    }

    private HWND? FindWindow(AllowedApp app)
    {
        var catalog = GetCatalog();
        var windows = OpenWindows.Read();
        return catalog.Matcher.Find(catalog.IdentityOf(app), [.. windows.Select(window => window.Owner)]) is { } index
            ? windows[index].Handle
            : null;
    }

    private async Task<AppOpening> LaunchAsync(AllowedApp app)
    {
        var launching = Task.Run(() =>
        {
            var start = new ProcessStartInfo(app.Target)
            {
                UseShellExecute = true, // é o que um clique duplo faz
                // Sem isto, o aplicativo herdaria a pasta do MeuDeck e não deixaria apagá-la enquanto estivesse aberto.
                WorkingDirectory = Path.IsPathFullyQualified(app.Target)
                    ? Path.GetDirectoryName(app.Target)
                    : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            Process.Start(start)?.Dispose();
        });
        try
        {
            await launching.WaitAsync(LaunchPatience);
            return AppOpening.Opened;
        }
        catch (TimeoutException)
        {
            // O Windows segura o pedido enquanto a pergunta de administrador está na tela.
            _ = launching.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
            return Process.GetProcessesByName("consent").Length > 0 ? AppOpening.NeedsConfirmation : AppOpening.Opened;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is FileNotFound or PathNotFound)
        {
            return AppOpening.NotFound;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Cancelled)
        {
            return AppOpening.Cancelled;
        }
        catch (Win32Exception ex)
        {
            logger.LogWarning(ex, "{Aplicativo} não abriu.", app.Name);
            return AppOpening.Failed;
        }
    }

    /// <summary>
    /// Um aplicativo demorado costuma aparecer atrás das outras janelas. Espera a dele e a traz para a
    /// frente, a não ser que a pessoa já tenha ido para outra janela.
    /// </summary>
    private async Task BringWhenReadyAsync(AllowedApp app, HWND before, CancellationToken cancellation)
    {
        try
        {
            var deadline = Environment.TickCount64 + (long)WindowPatience.TotalMilliseconds;
            while (Environment.TickCount64 < deadline)
            {
                await Task.Delay(CheckInterval, cancellation);
                if (FindWindow(app) is not { } window) continue;

                await Task.Delay(SelfActivationTime, cancellation);
                if (Foreground.Current == before || Foreground.Current.IsNull) await Foreground.BringAsync(window);
                return;
            }
        }
        catch (OperationCanceledException)
        {
            // A pessoa já tocou em outro aplicativo.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Não foi possível acompanhar a abertura de {Aplicativo}.", app.Name);
        }
    }

    private CancellationToken StopFollowing()
    {
        lock (_gate)
        {
            _following.Cancel();
            _following = new CancellationTokenSource();
            return _following.Token;
        }
    }

    private Catalog GetCatalog() => _catalog ?? ReadCatalogAsync().GetAwaiter().GetResult();

    private async Task<Catalog> ReadCatalogAsync() => _catalog = new Catalog(await StaThread.Run(StartMenu.Read));

    private sealed class Catalog(IReadOnlyList<InstalledApp> apps)
    {
        private readonly Dictionary<string, AppIdentity> _identities = apps
            .DistinctBy(app => app.Target, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(app => app.Target, app => app.Identity, StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<InstalledApp> Apps => apps;

        public AppMatcher Matcher { get; } =
            new(apps.Select(app => app.Identity), Environment.GetFolderPath(Environment.SpecialFolder.Windows));

        /// <summary>O que não veio do Menu Iniciar é um programa escolhido pelo caminho.</summary>
        public AppIdentity IdentityOf(AllowedApp app) =>
            _identities.GetValueOrDefault(app.Target) ?? StartMenu.FromFile(app.Target).Identity;
    }
}
