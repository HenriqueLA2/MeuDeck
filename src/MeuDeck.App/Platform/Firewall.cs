using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Windows.Win32.NetworkManagement.WindowsFirewall;

namespace MeuDeck.App.Platform;

/// <param name="IsAllowed">Existe a regra que deixa o celular chegar ao MeuDeck. Nulo se não deu para conferir.</param>
/// <param name="BlocksEverything">O Windows está ignorando até as regras de liberação na rede atual.</param>
internal sealed record FirewallReport(bool? IsAllowed, bool BlocksEverything, string Details);

/// <summary>
/// Confere e cria a regra do firewall do Windows: só este programa, uma porta e aparelhos da mesma
/// sub-rede. Ela vale em redes públicas e privadas, para ninguém precisar tornar a rede inteira
/// privada; quem decide em quais redes atender é o próprio app, em <see cref="Core.Security.NetworkPermissions"/>.
/// </summary>
internal static class Firewall
{
    public const string ElevatedArgument = "--allow-firewall";

    private const string RuleName = "MeuDeck (painel no celular)";
    private const string SameSubnet = "LocalSubnet";
    private const int Tcp = 6;
    private const int AnyProtocol = 256;
    private const int UserCanceled = 1223;

    private static readonly NET_FW_PROFILE_TYPE2[] Profiles =
    [
        NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_DOMAIN,
        NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_PRIVATE,
        NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_PUBLIC,
    ];

    private static string Executable => Environment.ProcessPath!;

    /// <summary>Lê a situação atual. Não exige administrador.</summary>
    public static FirewallReport Check(int port)
    {
        try
        {
            var policy = (INetFwPolicy2)new NetFwPolicy2();
            // A regra precisa valer em todos os tipos de rede: assim, trocar entre pública e privada
            // depois não derruba o celular nem pede administrador de novo.
            var rules = RulesForThisApp(policy).ToList();
            var isBlocked = rules.Any(rule => rule.Action == NET_FW_ACTION.NET_FW_ACTION_BLOCK);
            var covered = rules
                .Where(rule => rule.Action == NET_FW_ACTION.NET_FW_ACTION_ALLOW
                    && rule.Protocol is Tcp or AnyProtocol
                    && CoversPort(ComText.Take(rule.LocalPorts), port))
                .Aggregate(0, (profiles, rule) => profiles | rule.Profiles);
            var isAllowed = Profiles.All(profile => (covered & (int)profile) != 0 || !policy.get_FirewallEnabled(profile));
            var blocksEverything = Profiles.Any(profile =>
                (policy.CurrentProfileTypes & (int)profile) != 0 && policy.get_BlockAllInboundTraffic(profile));

            var details = isBlocked ? "há uma regra bloqueando o MeuDeck" : isAllowed ? "liberado" : "falta a regra de liberação";
            if (blocksEverything) details += "; o Windows está bloqueando todas as conexões de entrada";
            return new FirewallReport(isAllowed && !isBlocked, blocksEverything, details);
        }
        catch (Exception ex) when (ex is COMException or NotImplementedException or InvalidCastException)
        {
            return new FirewallReport(null, false, $"não foi possível conferir ({ex.Message.Trim()})");
        }
    }

    /// <summary>
    /// Abre este mesmo programa como administrador só para criar a regra. Devolve falso se a pessoa
    /// recusar o pedido do Windows.
    /// </summary>
    public static bool RequestPermission(int port)
    {
        try
        {
            using var elevated = Process.Start(
                new ProcessStartInfo(Executable, [ElevatedArgument, port.ToString()]) { UseShellExecute = true, Verb = "runas" })!;
            elevated.WaitForExit();
            return elevated.ExitCode == 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == UserCanceled)
        {
            return false;
        }
    }

    /// <summary>
    /// Roda no processo com privilégios. Aceita apenas o número da porta: o programa liberado é
    /// sempre este, nunca um caminho recebido de fora.
    /// </summary>
    public static int RunElevated(string portText)
    {
        if (!ushort.TryParse(portText, out var port) || port < 1024) return 1;
        try
        {
            var policy = (INetFwPolicy2)new NetFwPolicy2();
            // O Windows cria regras de bloqueio quando alguém clica em "Cancelar" no aviso dele, e um
            // bloqueio vence qualquer liberação.
            foreach (var rule in RulesForThisApp(policy).Where(rule => rule.Action == NET_FW_ACTION.NET_FW_ACTION_BLOCK))
                rule.Enabled = false;

            RemoveOldRules(policy);
            AddRule(policy, port);
            return 0;
        }
        catch (COMException ex)
        {
            return ex.HResult;
        }
    }

    internal static bool CoversPort(string? ports, int port)
    {
        if (string.IsNullOrWhiteSpace(ports) || ports.Trim() == "*") return true;
        return ports.Split(',', StringSplitOptions.TrimEntries).Any(part =>
        {
            var range = part.Split('-');
            return int.TryParse(range[0], out var first)
                && int.TryParse(range[^1], out var last)
                && first <= port && port <= last;
        });
    }

    private static void AddRule(INetFwPolicy2 policy, int port)
    {
        var rule = (INetFwRule)new NetFwRule();
        ComText.Give(RuleName, value => rule.Name = value);
        ComText.Give(
            "Permite que o celular, na mesma rede local, abra o painel. O MeuDeck só atende nas redes permitidas nele.",
            value => rule.Description = value);
        ComText.Give(Executable, value => rule.ApplicationName = value);
        rule.Protocol = Tcp; // precisa vir antes das portas
        ComText.Give(port.ToString(), value => rule.LocalPorts = value);
        ComText.Give(SameSubnet, value => rule.RemoteAddresses = value);
        rule.Direction = NET_FW_RULE_DIRECTION.NET_FW_RULE_DIR_IN;
        rule.Action = NET_FW_ACTION.NET_FW_ACTION_ALLOW;
        rule.Profiles = Profiles.Aggregate(0, (all, profile) => all | (int)profile);
        rule.Enabled = true;
        policy.Rules.Add(rule);
    }

    private static void RemoveOldRules(INetFwPolicy2 policy)
    {
        var count = AllRules(policy).Count(rule => ComText.Take(rule.Name) == RuleName);
        for (; count > 0; count--) ComText.Give(RuleName, policy.Rules.Remove);
    }

    private static IEnumerable<INetFwRule> RulesForThisApp(INetFwPolicy2 policy) =>
        AllRules(policy).Where(rule =>
            rule.Enabled
            && rule.Direction == NET_FW_RULE_DIRECTION.NET_FW_RULE_DIR_IN
            && ComText.Take(rule.ApplicationName) is { } path
            && string.Equals(Environment.ExpandEnvironmentVariables(path), Executable, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<INetFwRule> AllRules(INetFwPolicy2 policy)
    {
        var items = (IEnumVARIANT)policy.Rules._NewEnum;
        var item = new object[1];
        while (items.Next(1, item, IntPtr.Zero) == 0) yield return (INetFwRule)item[0];
    }
}
