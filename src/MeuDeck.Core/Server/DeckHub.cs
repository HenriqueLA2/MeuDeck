using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Editing;
using MeuDeck.Core.Network;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Server;

public sealed record ConnectedPhone(string DeviceId, string Name, IPAddress Address, DateTimeOffset ConnectedAt);

/// <summary>Reúne os celulares conectados, recebe os toques e as edições e distribui as atualizações.</summary>
public sealed class DeckHub(
    string machineName, ConfigStore config, LiveState live, DeviceRegistry devices, ActionDispatcher dispatcher,
    DeckEditor editor, TimeProvider time, ILogger<DeckHub> logger)
{
    /// <summary>Códigos de fechamento combinados com o painel (faixa 4000 a 4999, de uso livre).</summary>
    public const int AccessRevoked = 4001;

    private const int MaxSimultaneousPresses = 8;

    private readonly ConcurrentDictionary<DeckClient, byte> _clients = new();
    private volatile bool _closing;

    public IReadOnlyList<ConnectedPhone> Phones =>
        [.. _clients.Keys.Select(client => new ConnectedPhone(client.Device.Id, client.Device.Name, client.Address, client.ConnectedAt))];

    public event Action? PhonesChanged;

    public bool IsConnected(string deviceId) => _clients.Keys.Any(client => client.Device.Id == deviceId);

    /// <param name="route">Por qual endereço do PC ele chegou.</param>
    internal async Task RunAsync(
        WebSocket socket, PairedDevice device, IPAddress address, PhoneRoute? route, string panelVersion, CancellationToken aborted)
    {
        using var client = new DeckClient(socket, device, address, time.GetUtcNow(), aborted);
        _clients[client] = 0;
        try
        {
            // Se o acesso foi revogado entre a conferência da chave e este ponto, a revogação não achou o cliente.
            if (devices.Devices.All(known => known.Id != device.Id)) client.Close((WebSocketCloseStatus)AccessRevoked, "Acesso removido.");
            // O mesmo vale para quem conecta no instante em que o servidor está fechando.
            if (_closing) SayGoodbye(client);

            logger.LogInformation("{Nome} conectou de {Endereco}.", device.Name, address);
            devices.MarkSeen(device.Id, route);
            PhonesChanged?.Invoke();
            client.Send(ServerMessages.Hello(machineName, panelVersion, device.Name));
            client.Send(ServerMessages.Layout(config.Current));
            client.Send(ServerMessages.Live(live));

            var pressesRunning = 0;
            await client.RunAsync(message =>
            {
                switch (message.Type)
                {
                    case "ping":
                        client.Send(ServerMessages.Pong(message.Seq));
                        break;
                    case "press" when Interlocked.Increment(ref pressesRunning) <= MaxSimultaneousPresses:
                        // Não espera a ação terminar: um app lento para abrir não pode segurar os outros botões.
                        _ = PressAsync(client, message).ContinueWith(
                            _ => Interlocked.Decrement(ref pressesRunning), TaskScheduler.Default);
                        break;
                    case "press":
                        Interlocked.Decrement(ref pressesRunning);
                        client.Send(ServerMessages.Result(message.Seq, new ActionResult(false, "Muitos toques de uma vez.")));
                        break;
                    case "catalog":
                        client.Send(ServerMessages.Catalog(message.Seq, editor.Catalog, config.Current));
                        break;
                    // Uma por vez e na ordem em que chegam: cada mudança parte do resultado da anterior.
                    case "edit" when message.Edit is { } edit:
                        client.Send(ServerMessages.Result(message.Seq, editor.Apply(edit)));
                        break;
                }
            });
        }
        finally
        {
            _clients.TryRemove(client, out _);
            logger.LogInformation("{Nome} desconectou.", device.Name);
            PhonesChanged?.Invoke();
        }
    }

    public void BroadcastLayout()
    {
        Broadcast(ServerMessages.Layout(config.Current));
        BroadcastLiveState();
    }

    public void BroadcastLiveState() => Broadcast(ServerMessages.Live(live));

    /// <summary>Deixa de obedecer na hora um celular que perdeu o acesso, e encerra as conexões dele.</summary>
    public void Disconnect(string deviceId)
    {
        foreach (var client in _clients.Keys.Where(client => client.Device.Id == deviceId))
            client.Close((WebSocketCloseStatus)AccessRevoked, "Acesso removido.");
    }

    /// <summary>Volta a aceitar celulares depois de <see cref="CloseAllAsync"/>.</summary>
    internal void Reopen() => _closing = false;

    /// <summary>Avisa os celulares que o PC está fechando, para mostrarem isso na hora.</summary>
    internal async Task CloseAllAsync(TimeSpan wait)
    {
        _closing = true;
        foreach (var client in _clients.Keys) SayGoodbye(client);

        var deadline = Environment.TickCount64 + (long)wait.TotalMilliseconds;
        while (!_clients.IsEmpty && Environment.TickCount64 < deadline) await Task.Delay(20);
    }

    private void Broadcast(object message)
    {
        foreach (var client in _clients.Keys) client.Send(message);
    }

    private static void SayGoodbye(DeckClient client) =>
        client.Close(WebSocketCloseStatus.EndpointUnavailable, "MeuDeck foi fechado.");

    private async Task PressAsync(DeckClient client, ClientMessage message)
    {
        try
        {
            var result = await dispatcher.PressAsync(message.Button, new Press(client.Device, message.Confirmed), client.Stopped);
            client.Send(ServerMessages.Result(message.Seq, result));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // O celular saiu antes da resposta.
        }
    }
}
