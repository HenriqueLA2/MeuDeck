using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using MeuDeck.Core.Network;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Server;

/// <summary>
/// Primeira barreira, antes do HTTPS: corta quem não está em uma rede permitida, impede que um aparelho só ocupe
/// todas as conexões e manda para https:// quem digitou o endereço sem o "https" no começo.
/// </summary>
internal sealed class ConnectionGate(LanMonitor lan, HostPolicy hosts, ILogger<ConnectionGate> logger)
{
    private const byte TlsHandshake = 0x16;
    private const int MaxPlainRequestBytes = 4096;
    /// <summary>Um navegador usa até 7: seis para arquivos e o WebSocket. Sobra para mais de uma aba.</summary>
    private const int MaxPerDevice = 20;
    private static readonly TimeSpan FirstBytesTimeout = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<IPAddress, int> _open = new();

    public async Task HandleAsync(ConnectionContext connection, ConnectionDelegate next)
    {
        if (connection.RemoteEndPoint is not IPEndPoint remote || !lan.CanConnect(remote.Address))
        {
            logger.LogWarning("Conexão recusada de fora das redes permitidas: {Endereco}.", connection.RemoteEndPoint);
            connection.Abort();
            return;
        }
        if (_open.AddOrUpdate(remote.Address, 1, (_, count) => count + 1) > MaxPerDevice)
        {
            Leave(remote.Address);
            connection.Abort();
            return;
        }
        try
        {
            await LetInAsync(connection, next);
        }
        finally
        {
            Leave(remote.Address);
        }
    }

    private void Leave(IPAddress device)
    {
        // Tirar quem chegou a zero evita que a lista cresça com cada aparelho que já passou por aqui.
        if (_open.AddOrUpdate(device, 0, (_, count) => count - 1) == 0) _open.TryRemove(new(device, 0));
    }

    private async Task LetInAsync(ConnectionContext connection, ConnectionDelegate next)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(connection.ConnectionClosed);
        timeout.CancelAfter(FirstBytesTimeout);
        try
        {
            var input = connection.Transport.Input;
            var first = await input.ReadAsync(timeout.Token);
            var isEmpty = first.Buffer.IsEmpty;
            var isTls = !isEmpty && first.Buffer.FirstSpan[0] == TlsHandshake;
            // Devolve os bytes: só espiamos, quem lê de verdade é a próxima camada.
            input.AdvanceTo(first.Buffer.Start);
            if (isEmpty) return;

            if (!isTls)
            {
                await RedirectToHttpsAsync(connection, timeout.Token);
                return;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ConnectionResetException)
        {
            return;
        }
        await next(connection);
    }

    private async Task RedirectToHttpsAsync(ConnectionContext connection, CancellationToken cancellation)
    {
        var input = connection.Transport.Input;
        string request;
        while (true)
        {
            var read = await input.ReadAsync(cancellation);
            request = Encoding.ASCII.GetString(read.Buffer);
            var complete = request.Contains("\r\n\r\n", StringComparison.Ordinal);
            input.AdvanceTo(read.Buffer.Start, read.Buffer.End);
            if (complete) break;
            if (read.IsCompleted || request.Length > MaxPlainRequestBytes) return;
        }

        var host = request.Split("\r\n")
            .Where(line => line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
            .Select(line => line[5..].Trim())
            .FirstOrDefault("")
            .Split(':');

        // O nome precisa ser deste PC e a porta, um número: nada mais do pedido volta na resposta.
        var response = host is [var name, var port] && hosts.IsAllowedHost(name) && ushort.TryParse(port, NumberStyles.None, null, out _)
            ? $"HTTP/1.1 307 Temporary Redirect\r\nLocation: https://{name}:{port}/\r\n"
            : "HTTP/1.1 400 Bad Request\r\n";
        await connection.Transport.Output.WriteAsync(
            Encoding.ASCII.GetBytes($"{response}Content-Length: 0\r\nConnection: close\r\n\r\n"), cancellation);
    }
}
