using System.Net;
using MeuDeck.Core.Network;
using Microsoft.AspNetCore.Http;

namespace MeuDeck.Core.Server;

/// <summary>
/// Confere por qual endereço e a partir de qual página o pedido chegou. Isso barra dois ataques em
/// que um site aberto no celular tenta usar o navegador para falar com o PC: DNS rebinding (o nome
/// do site passa a apontar para o IP do PC) e WebSocket ou formulário vindos de outra página.
/// </summary>
internal sealed class HostPolicy(LanMonitor lan)
{
    public bool IsAllowedHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var address)
            && (IPAddress.IsLoopback(address) || lan.AllowedAddresses.Any(own => own.Address.Equals(address))));

    /// <summary>O navegador sempre envia Origin em POST e WebSocket; tem que ser o próprio painel.</summary>
    public static bool IsFromPanel(HttpRequest request) =>
        string.Equals(request.Headers.Origin, $"https://{request.Host}", StringComparison.OrdinalIgnoreCase);
}
