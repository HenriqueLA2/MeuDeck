using System.Runtime.InteropServices;
using System.Text;
using MeuDeck.App.Platform;

namespace MeuDeck.App;

/// <summary>Texto para colar em um pedido de ajuda. Não inclui PIN, chaves, botões nem o que está tocando.</summary>
internal static class Diagnostics
{
    public static string Describe(DeckController controller)
    {
        var runtime = controller.Runtime;
        var text = new StringBuilder()
            .AppendLine($"MeuDeck {Application.ProductVersion}")
            .AppendLine($"Sistema: {RuntimeInformation.OSDescription}, {RuntimeInformation.FrameworkDescription}")
            .AppendLine($"Situação: {controller.Readiness}")
            .AppendLine($"Inicia com o Windows: {(WindowsStartup.IsEnabled ? "sim" : "não")}")
            .AppendLine($"Avisa sobre versão nova: {(runtime.Updates!.IsEnabled ? "sim" : "não")}; mais nova: {runtime.Updates.Available?.Name ?? "nenhuma"}")
            .AppendLine($"Servidor: {runtime.Server.Status}, porta {runtime.Server.Port}")
            .AppendLine($"Firewall: {controller.FirewallDetails}")
            .AppendLine("Redes: " + JoinOrNone(runtime.Lan.Addresses.Select(lan =>
                $"{lan.AdapterName} {lan.Address}/{lan.PrefixLength}{(lan.HasGateway ? "" : " (sem roteador)")}, "
                + (lan.Network is null ? "não reconhecida" : runtime.Networks.IsAllowed(lan.Network) ? "permitida" : "não permitida"))))
            .AppendLine("Conectados: " + JoinOrNone(runtime.Hub.Phones.Select(phone => $"{phone.Name} ({phone.Address})")))
            .AppendLine($"Autorizados: {runtime.Devices.Devices.Count}")
            .AppendLine($"Mídia: modo {runtime.Media.Mode}, player {(runtime.Media.State.IsOpen ? "encontrado" : "não encontrado")}; {runtime.Media.Details}")
            .AppendLine("Aplicativos: " + JoinOrNone(runtime.Apps.All.Select(app => app.Name)))
            .AppendLine($"OBS: {runtime.Obs.State.Description}; "
                + $"porta e senha {(runtime.ObsConfiguration.Manual is null ? "lidas do OBS" : "digitadas")}")
            .AppendLine()
            .AppendLine($"Última falha: {runtime.Crashes.ReadLast() ?? "nenhuma"}")
            .AppendLine()
            .AppendLine("Registro:");
        foreach (var line in runtime.RecentLogLines) text.AppendLine(line);
        // O caminho dos arquivos costuma ter o nome da pessoa, e este texto vai para um pedido de ajuda público.
        return text.ToString().Replace(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%UserProfile%", StringComparison.OrdinalIgnoreCase);
    }

    private static string JoinOrNone(IEnumerable<string> items) => string.Join("; ", items.DefaultIfEmpty("nenhum"));
}
