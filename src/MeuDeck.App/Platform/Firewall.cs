using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Windows.Win32.Foundation;
using Windows.Win32.NetworkManagement.WindowsFirewall;

namespace MeuDeck.App.Platform;

/// <param name="IsAllowed">O celular consegue chegar até o MeuDeck. Nulo se não deu para conferir.</param>
/// <param name="IsPublicNetwork">O Windows marcou a rede atual como pública, onde a liberação não vale.</param>
internal sealed record FirewallReport(bool? IsAllowed, bool IsPublicNetwork, string Details);

/// <summary>
/// Confere e cria a regra do firewall do Windows. A regra é a mais estreita possível: só este
/// programa, uma porta, redes privadas e aparelhos da mesma sub-rede.
/// </summary>
internal static class Firewall
{
    public const string ElevatedArgument = "--allow-firewall";

    private const string RuleName = "MeuDeck (painel no celular)";
    private const string SameSubnet = "LocalSubnet";
    private const int Tcp = 6;
    private const int AnyProtocol = 256;
    private const int UserCanceled = 1223;
    private const int PrivateProfile = (int)NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_PRIVATE;
    private const int DomainProfile = (int)NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_DOMAIN;
    private const int PublicProfile = (int)NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_PUBLIC;

    private static string Executable => Environment.ProcessPath!;

    /// <summary>Lê a situação atual. Não exige administrador.</summary>
    public static FirewallReport Check(int port)
    {
        try
        {
            var policy = (INetFwPolicy2)new NetFwPolicy2();
            var isPublic = IsPublicOnly(policy.CurrentProfileTypes);
            if (!policy.get_FirewallEnabled(NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_PRIVATE))
                return new FirewallReport(true, isPublic, "firewall do Windows desligado");

            var rules = RulesForThisApp(policy).Where(rule => (rule.Profiles & PrivateProfile) != 0).ToList();
            var isBlocked = rules.Any(rule => rule.Action == NET_FW_ACTION.NET_FW_ACTION_BLOCK);
            var isAllowed = rules.Any(rule =>
                rule.Action == NET_FW_ACTION.NET_FW_ACTION_ALLOW
                && rule.Protocol is Tcp or AnyProtocol
                && CoversPort(Take(rule.LocalPorts), port));

            var details = isBlocked ? "há uma regra bloqueando o MeuDeck" : isAllowed ? "liberado" : "falta a regra de liberação";
            if (policy.get_BlockAllInboundTraffic(NET_FW_PROFILE_TYPE2.NET_FW_PROFILE2_PRIVATE))
                details += "; o Windows está configurado para bloquear todas as conexões de entrada";
            return new FirewallReport(isAllowed && !isBlocked, isPublic, details);
        }
        catch (Exception ex) when (ex is COMException or NotImplementedException or InvalidCastException)
        {
            return new FirewallReport(null, false, $"não foi possível conferir ({ex.Message.Trim()})");
        }
    }

    /// <summary>
    /// Consulta rápida, para perceber quando a pessoa muda a rede para privada. Nulo se não deu para
    /// conferir.
    /// </summary>
    public static bool? IsOnPublicNetwork()
    {
        try
        {
            return IsPublicOnly(((INetFwPolicy2)new NetFwPolicy2()).CurrentProfileTypes);
        }
        catch (Exception ex) when (ex is COMException or NotImplementedException or InvalidCastException)
        {
            return null;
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

    private static bool IsPublicOnly(int profiles) =>
        (profiles & PublicProfile) != 0 && (profiles & (PrivateProfile | DomainProfile)) == 0;

    private static void AddRule(INetFwPolicy2 policy, int port)
    {
        var rule = (INetFwRule)new NetFwRule();
        Give(RuleName, value => rule.Name = value);
        Give("Permite que o celular, na mesma rede local, abra o painel do MeuDeck.", value => rule.Description = value);
        Give(Executable, value => rule.ApplicationName = value);
        rule.Protocol = Tcp; // precisa vir antes das portas
        Give(port.ToString(), value => rule.LocalPorts = value);
        Give(SameSubnet, value => rule.RemoteAddresses = value);
        rule.Direction = NET_FW_RULE_DIRECTION.NET_FW_RULE_DIR_IN;
        rule.Action = NET_FW_ACTION.NET_FW_ACTION_ALLOW;
        rule.Profiles = PrivateProfile;
        rule.Enabled = true;
        policy.Rules.Add(rule);
    }

    private static void RemoveOldRules(INetFwPolicy2 policy)
    {
        var count = AllRules(policy).Count(rule => Take(rule.Name) == RuleName);
        for (; count > 0; count--) Give(RuleName, policy.Rules.Remove);
    }

    private static IEnumerable<INetFwRule> RulesForThisApp(INetFwPolicy2 policy) =>
        AllRules(policy).Where(rule =>
            rule.Enabled
            && rule.Direction == NET_FW_RULE_DIRECTION.NET_FW_RULE_DIR_IN
            && Take(rule.ApplicationName) is { } path
            && string.Equals(Environment.ExpandEnvironmentVariables(path), Executable, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<INetFwRule> AllRules(INetFwPolicy2 policy)
    {
        var items = (IEnumVARIANT)policy.Rules._NewEnum;
        var item = new object[1];
        while (items.Next(1, item, IntPtr.Zero) == 0) yield return (INetFwRule)item[0];
    }

    /// <summary>Copia um texto devolvido pelo COM e libera a memória dele.</summary>
    private static string? Take(BSTR value)
    {
        try
        {
            return value.ToString();
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }

    /// <summary>Entrega um texto ao COM, que faz a própria cópia, e libera o original.</summary>
    private static void Give(string text, Action<BSTR> receive)
    {
        var value = Marshal.StringToBSTR(text);
        try
        {
            receive((BSTR)value);
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }
}
