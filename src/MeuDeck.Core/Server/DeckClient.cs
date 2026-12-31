using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using MeuDeck.Core.Config;
using MeuDeck.Core.Security;

namespace MeuDeck.Core.Server;

/// <summary>Uma conexão WebSocket aberta com um celular.</summary>
internal sealed class DeckClient(
    WebSocket socket, PairedDevice device, IPAddress address, DateTimeOffset connectedAt, CancellationToken aborted) : IDisposable
{
    private const int MaxMessageBytes = 16 * 1024;
    private const int MaxPendingMessages = 64;
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
    // Um WebSocket só aceita um envio por vez, então tudo o que sai passa por esta fila.
    private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(MaxPendingMessages);
    private volatile bool _isClosing;

    public PairedDevice Device => device;

    public IPAddress Address => address;

    public DateTimeOffset ConnectedAt => connectedAt;

    public CancellationToken Stopped => _stop.Token;

    public void Send(object message)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, DeckJson.Wire);
        // Fila cheia: o celular parou de receber. Ao reconectar, ele busca o estado completo.
        if (!_outbox.Writer.TryWrite(new Outgoing(payload, null, null))) Abort();
    }

    /// <summary>
    /// Encerra a conexão. A partir daqui, nada que o celular mandar é obedecido, mesmo que ele não leia a despedida
    /// e segure a conexão aberta de propósito.
    /// </summary>
    public void Close(WebSocketCloseStatus status, string reason)
    {
        _isClosing = true;
        if (_outbox.Writer.TryWrite(new Outgoing(null, status, reason))) Abort(after: CloseTimeout);
        else Abort();
    }

    public async Task RunAsync(Action<ClientMessage> onMessage)
    {
        var sending = SendLoopAsync();
        try
        {
            await ReceiveLoopAsync(onMessage);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // Wi-Fi caiu ou o navegador fechou: é o fim normal de uma conexão.
        }
        finally
        {
            _outbox.Writer.TryComplete();
            await sending;
        }
    }

    public void Dispose() => _stop.Dispose();

    private void Abort(TimeSpan? after = null)
    {
        try
        {
            if (after is { } delay) _stop.CancelAfter(delay);
            else _stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A conexão terminou enquanto a mensagem era preparada.
        }
    }

    private async Task ReceiveLoopAsync(Action<ClientMessage> onMessage)
    {
        var buffer = new byte[MaxMessageBytes];
        while (true)
        {
            var length = 0;
            ValueWebSocketReceiveResult part;
            do
            {
                if (length == buffer.Length)
                {
                    Close(WebSocketCloseStatus.MessageTooBig, "Mensagem grande demais.");
                    return;
                }
                part = await socket.ReceiveAsync(buffer.AsMemory(length), _stop.Token);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    Close(WebSocketCloseStatus.NormalClosure, "");
                    return;
                }
                length += part.Count;
            }
            while (!part.EndOfMessage);

            if (!_isClosing && Parse(buffer.AsSpan(0, length)) is { } message) onMessage(message);
        }
    }

    private async Task SendLoopAsync()
    {
        try
        {
            await foreach (var item in _outbox.Reader.ReadAllAsync(_stop.Token))
            {
                if (item.Payload is not null)
                {
                    await socket.SendAsync(item.Payload, WebSocketMessageType.Text, true, _stop.Token);
                    continue;
                }
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await socket.CloseOutputAsync(item.CloseStatus!.Value, item.Reason, _stop.Token);
                return;
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // A leitura percebe a queda e encerra a conexão.
        }
    }

    private static ClientMessage? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            return JsonSerializer.Deserialize<ClientMessage>(json, DeckJson.Wire);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null; // o segundo é como o .NET recusa uma mudança que não diz de que tipo é
        }
    }

    private sealed record Outgoing(byte[]? Payload, WebSocketCloseStatus? CloseStatus, string? Reason);
}
