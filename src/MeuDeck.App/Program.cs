using MeuDeck.App.Platform;
using MeuDeck.Core;
using MeuDeck.Core.Config;

namespace MeuDeck.App;

internal static class Program
{
    private static int _crashShown;

    [STAThread]
    private static int Main(string[] args)
    {
        // Cópia com privilégios de administrador, aberta só para criar a regra do firewall.
        if (args is [Firewall.ElevatedArgument, var port]) return Firewall.RunElevated(port);

        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        var dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MeuDeck");
        Application.ThreadException += (_, e) => ReportCrash(dataFolder, e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(dataFolder, (Exception)e.ExceptionObject);

        var isStartup = args is [WindowsStartup.Argument];
        // Antes de fechar o MeuDeck que já está aberto: se este arquivo é antigo demais, é o outro que continua.
        if (!TryOpen(() => DeckRuntime.CheckData(dataFolder))) return 1;
        using var instance = SingleInstance.TryAcquire(Application.ProductVersion, showOther: !isStartup);
        if (instance is null) return 0;

        TrayApplication app = null!;
        if (!TryOpen(() => app = new TrayApplication(instance, dataFolder, showWindow: !isStartup))) return 1;
        WindowsStartup.FollowThisFile();
        using (app) Application.Run(app);
        return 0;
    }

    /// <summary>Falso se os arquivos do MeuDeck não podem ser usados agora e a pessoa desistiu de esperar.</summary>
    private static bool TryOpen(Action open)
    {
        while (true)
        {
            try
            {
                open();
                return true;
            }
            catch (DataFileException problem)
            {
                var buttons = problem.CanRetry ? MessageBoxButtons.RetryCancel : MessageBoxButtons.OK;
                if (MessageBox.Show(problem.Message, "MeuDeck", buttons, MessageBoxIcon.Warning) != DialogResult.Retry) return false;
            }
        }
    }

    private static void ReportCrash(string dataFolder, Exception exception)
    {
        var file = Path.Combine(dataFolder, "logs", "falhas.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.AppendAllText(file, $"{DateTime.Now:s} {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (IOException)
        {
            // Sem onde gravar, resta a mensagem na tela.
        }
        // Um erro que se repete vai todo para o arquivo, mas aparece na tela uma vez só.
        if (Interlocked.Exchange(ref _crashShown, 1) == 1) return;
        MessageBox.Show(
            $"O MeuDeck encontrou um erro:\n\n{exception.Message}\n\nOs detalhes estão em:\n{file}",
            "MeuDeck", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
