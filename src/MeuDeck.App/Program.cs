using MeuDeck.App.Platform;

namespace MeuDeck.App;

internal static class Program
{
    private static int _crashShown;

    [STAThread]
    private static int Main(string[] args)
    {
        // Cópia com privilégios de administrador, aberta só para criar a regra do firewall.
        if (args is [Firewall.ElevatedArgument, var port]) return Firewall.RunElevated(port);

        using var instance = SingleInstance.TryAcquire(Application.ProductVersion);
        if (instance is null) return 0;

        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        var dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MeuDeck");
        Application.ThreadException += (_, e) => ReportCrash(dataFolder, e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(dataFolder, (Exception)e.ExceptionObject);

        using var app = new TrayApplication(instance, dataFolder);
        Application.Run(app);
        return 0;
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
