using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace MeuDeck.Core.Obs;

/// <summary>O OBS recusou a senha.</summary>
internal sealed class ObsPasswordException() : Exception("O OBS recusou a senha.");

/// <summary>O OBS recebeu o pedido, mas não o cumpriu.</summary>
public sealed class ObsRequestException(int code, string? comment) : Exception($"O OBS respondeu {code}: {comment}")
{
    private const int NotReady = 207;

    /// <summary>
    /// O OBS aceita conexões antes de terminar de abrir e durante a troca de coleção de cenas, mas nesses
    /// momentos recusa os pedidos.
    /// </summary>
    public bool IsNotReady => code == NotReady;
}

internal sealed record ObsEvent(string Type, JsonElement Data);

/// <summary>
/// Uma conexão com o obs-websocket 5, que vem no OBS desde a versão 28. Protocolo:
/// https://github.com/obsproject/obs-websocket/blob/master/docs/generated/protocol.md
/// </summary>
internal sealed class ObsConnection : IAsyncDisposable
{
    private const int Hello = 0;
    private const int Identify = 1;
    private const int Identified = 2;
    private const int Reidentify = 3;
    private const int Event = 5;
    private const int Request = 6;
    private const int RequestResponse = 7;

    private const int RpcVersion = 1;
    private const int AuthenticationFailed = 4009;
    /// <summary>
    /// Avisos gerais, como o de que o OBS está fechando, de configuração, de cenas, de entradas de som, de transições
    /// e de live e gravação.
    /// </summary>
    private const int Subscriptions = (1 << 0) | (1 << 1) | (1 << 2) | (1 << 3) | (1 << 4) | (1 << 6);
    /// <summary>O volume de cada fonte no ar, vinte vezes por segundo.</summary>
    private const int VolumeMeters = 1 << 16;
    private const int MaxMessageBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(4);

    private readonly ClientWebSocket _socket = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly SemaphoreSlim _listening = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Channel<ObsEvent> _events = Channel.CreateUnbounded<ObsEvent>();
    private Task _receiving = Task.CompletedTask;
    private volatile Action<JsonElement>? _meter;
    private int _lastRequest;

    private ObsConnection()
    {
        _socket.Options.AddSubProtocol("obswebsocket.json");
        _socket.Options.Proxy = null;
    }

    /// <summary>Eventos do OBS, em ordem. Termina quando a conexão termina, com o motivo se ela caiu.</summary>
    public ChannelReader<ObsEvent> Events => _events.Reader;

    public static async Task<ObsConnection> OpenAsync(int port, string? password, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(HandshakeTimeout);
        var connection = new ObsConnection();
        try
        {
            await connection._socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), timeout.Token);
            await connection.IdentifyAsync(password, timeout.Token);
        }
        catch (Exception ex)
        {
            await connection.DisposeAsync();
            if (ex is OperationCanceledException && !cancellation.IsCancellationRequested) throw new TimeoutException("O OBS não respondeu a tempo.");
            throw;
        }
        connection._receiving = connection.ReceiveAsync();
        return connection;
    }

    /// <exception cref="ObsRequestException">O OBS recusou o pedido.</exception>
    /// <exception cref="WebSocketException">A conexão caiu.</exception>
    /// <exception cref="TimeoutException">O OBS não respondeu.</exception>
    public async Task<JsonElement> RequestAsync(string type, object? data, CancellationToken cancellation)
    {
        var id = Interlocked.Increment(ref _lastRequest).ToString();
        var reply = _pending[id] = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await SendAsync(Request, new { requestType = type, requestId = id, requestData = data }, cancellation);
            var response = await reply.Task.WaitAsync(RequestTimeout, cancellation);

            var status = response.GetProperty("requestStatus");
            if (!status.GetProperty("result").GetBoolean())
                throw new ObsRequestException(
                    status.GetProperty("code").GetInt32(), status.TryGetProperty("comment", out var comment) ? comment.GetString() : null);
            return response.TryGetProperty("responseData", out var result) ? result : default;
        }
        catch (Exception ex) when (ex is InvalidOperationException
            || (ex is OperationCanceledException && !cancellation.IsCancellationRequested))
        {
            // É como o .NET conta que a conexão foi descartada no meio do pedido.
            throw new WebSocketException("A conexão com o OBS caiu.", ex);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// Escuta uma fonte pelo medidor de volume do OBS. Fora daqui, ele fica desligado: são avisos demais para o dia todo.
    /// </summary>
    /// <returns>
    /// Se veio algum som dela; o silêncio de um microfone quieto também conta. Nulo se ela não está no ar: o OBS só
    /// mede o que está.
    /// </returns>
    /// <exception cref="WebSocketException">A conexão caiu.</exception>
    public async Task<bool?> ListenAsync(string input, TimeSpan time, CancellationToken cancellation)
    {
        await _listening.WaitAsync(cancellation);
        try
        {
            bool? hasSound = null;
            var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _meter = levels =>
            {
                var level = levels.GetProperty("inputs").EnumerateArray().FirstOrDefault(level => level.GetProperty("inputName").GetString() == input);
                var isOnAir = level.ValueKind == JsonValueKind.Object;
                hasSound = isOnAir ? level.GetProperty("inputLevelsMul").GetArrayLength() > 0 : null;
                if (hasSound != false) answer.TrySetResult(); // o som ainda pode estar chegando
            };
            await SendAsync(Reidentify, new { eventSubscriptions = Subscriptions | VolumeMeters }, cancellation);
            await Task.WhenAny(answer.Task, _receiving, Task.Delay(time, cancellation));
            _meter = null;
            await SendAsync(Reidentify, new { eventSubscriptions = Subscriptions }, CancellationToken.None);
            return hasSound;
        }
        catch (Exception ex) when (ex is InvalidOperationException
            || (ex is OperationCanceledException && !cancellation.IsCancellationRequested))
        {
            throw new WebSocketException("A conexão com o OBS caiu.", ex);
        }
        finally
        {
            _meter = null;
            _listening.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Abort();
        await _receiving;
        _socket.Dispose();
        _sending.Dispose();
    }

    private async Task IdentifyAsync(string? password, CancellationToken cancellation)
    {
        var hello = await ReadAsync(cancellation);
        if (hello?.Operation != Hello) throw new InvalidDataException("O servidor nessa porta não é o do OBS.");

        // A senha não trafega: só a prova de que os dois lados a conhecem.
        string? proof = null;
        if (hello.Data.TryGetProperty("authentication", out var authentication))
        {
            var secret = Hash(password + authentication.GetProperty("salt").GetString());
            proof = Hash(secret + authentication.GetProperty("challenge").GetString());
        }
        await SendAsync(
            Identify, new { rpcVersion = RpcVersion, authentication = proof, eventSubscriptions = Subscriptions },
            cancellation);

        var answer = await ReadAsync(cancellation);
        if (answer?.Operation == Identified) return;
        if ((int?)_socket.CloseStatus == AuthenticationFailed) throw new ObsPasswordException();
        throw new InvalidDataException($"O OBS encerrou a conexão: {_socket.CloseStatusDescription}");
    }

    private async Task ReceiveAsync()
    {
        Exception? reason = null;
        try
        {
            while (await ReadAsync(CancellationToken.None) is { } message)
            {
                if (message.Operation == Event)
                {
                    var data = message.Data.TryGetProperty("eventData", out var details) ? details : default;
                    var type = message.Data.GetProperty("eventType").GetString()!;
                    if (type == "InputVolumeMeters") _meter?.Invoke(data);
                    else _events.Writer.TryWrite(new ObsEvent(type, data));
                }
                else if (message.Operation == RequestResponse
                    && _pending.TryGetValue(message.Data.GetProperty("requestId").GetString()!, out var reply))
                {
                    reply.TrySetResult(message.Data);
                }
            }
        }
        catch (Exception ex)
        {
            // Quase sempre o OBS fechou, ou a conexão foi descartada aqui. Quem espera por algo fica sabendo.
            reason = ex;
        }
        _events.Writer.TryComplete(reason);
        foreach (var reply in _pending.Values) reply.TrySetException(new WebSocketException("A conexão com o OBS caiu.", reason));
    }

    /// <summary>Lê uma mensagem inteira, ou nulo quando o OBS fecha a conexão.</summary>
    private async Task<Message?> ReadAsync(CancellationToken cancellation)
    {
        var buffer = new byte[16 * 1024];
        var content = new MemoryStream();
        while (true)
        {
            var part = await _socket.ReceiveAsync(buffer.AsMemory(), cancellation);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            content.Write(buffer, 0, part.Count);
            if (content.Length > MaxMessageBytes) throw new InvalidDataException("Mensagem grande demais.");
            if (!part.EndOfMessage) continue;

            var message = JsonSerializer.Deserialize<JsonElement>(content.GetBuffer().AsSpan(0, (int)content.Length));
            return new Message(message.GetProperty("op").GetInt32(), message.GetProperty("d"));
        }
    }

    private async Task SendAsync(int operation, object data, CancellationToken cancellation)
    {
        var message = JsonSerializer.SerializeToUtf8Bytes(new { op = operation, d = data });
        await _sending.WaitAsync(cancellation);
        try
        {
            // Cancelar no meio de um envio derruba a conexão inteira: um celular que sai da rede bem na hora
            // do toque não pode desconectar o OBS.
            await _socket.SendAsync(message, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally
        {
            _sending.Release();
        }
    }

    private static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private sealed record Message(int Operation, JsonElement Data);
}
