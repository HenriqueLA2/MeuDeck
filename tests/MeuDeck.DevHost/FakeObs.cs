using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace MeuDeck.DevHost;

/// <summary>
/// OBS de mentira: fala o obs-websocket 5 como o OBS 30 e o 33 de verdade foram observados falando,
/// inclusive nas esquisitices, como devolver as cenas de baixo para cima.
/// </summary>
/// <param name="reportsIds">Falso imita versões até a 30, que não informam o identificador das cenas.</param>
public sealed class FakeObs(string password = "segredo", bool reportsIds = true) : IAsyncDisposable
{
    private const string Salt = "sal";
    private const string Challenge = "desafio";

    private readonly Dictionary<string, string> _ids = [];
    private readonly SemaphoreSlim _sending = new(1, 1);
    private WebApplication? _app;
    private WebSocket? _client;
    private List<string> _scenes = ["Início", "Jogo", "Câmera"];
    private int _requestsBeforeReady;

    public int Port { get; private set; }

    public string ActiveScene { get; private set; } = "Início";

    public bool ReportsIds { get; set; } = reportsIds;

    public int Connections { get; private set; }

    public int RefusedPasswords { get; private set; }

    /// <summary>
    /// Abre na mesma porta de antes. Como no OBS de verdade, a conexão é aceita antes de ele terminar de
    /// abrir, e os primeiros pedidos são recusados.
    /// </summary>
    public async Task OpenAsync()
    {
        _requestsBeforeReady = 2;
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, Port));
        _app = builder.Build();
        _app.UseWebSockets();
        _app.Map("/", async context =>
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync("obswebsocket.json");
            await ServeAsync(socket);
        });
        await _app.StartAsync();
        Port = new Uri(_app.Urls.Single()).Port;
    }

    public async Task CloseAsync()
    {
        _client?.Abort();
        if (_app is not null) await _app.DisposeAsync();
        _app = null;
    }

    public ValueTask DisposeAsync() => new(CloseAsync());

    // O que a pessoa faria na janela do OBS:

    public async Task SwitchAsync(string scene)
    {
        if (scene == ActiveScene) return; // o OBS só avisa quando muda
        ActiveScene = scene;
        await SendEventAsync("CurrentProgramSceneChanged", DescribeScene(scene));
    }

    public async Task RenameAsync(string before, string after)
    {
        _ids[after] = IdOf(before);
        _ids.Remove(before);
        _scenes[_scenes.IndexOf(before)] = after;
        if (ActiveScene == before) ActiveScene = after;
        var details = DescribeScene(after);
        details["oldSceneName"] = before;
        await SendEventAsync("SceneNameChanged", details);
    }

    public Task SetScenesAsync(params string[] scenes)
    {
        // Uma cena recriada com o mesmo nome é outra cena, com outro identificador.
        foreach (var removed in _scenes.Except(scenes)) _ids.Remove(removed);
        _scenes = [.. scenes];
        return SendEventAsync("SceneListChanged", new JsonObject { ["scenes"] = DescribeScenes() });
    }

    /// <summary>Uma mensagem fora do combinado, como a de uma versão futura do OBS.</summary>
    public Task SendNonsenseAsync() => _client!.SendAsync("[]"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);

    private async Task ServeAsync(WebSocket socket)
    {
        Connections++;
        var buffer = new byte[64 * 1024];
        await SendAsync(socket, 0, new JsonObject
        {
            ["obsWebSocketVersion"] = "5.7.6", ["rpcVersion"] = 1,
            ["authentication"] = new JsonObject { ["challenge"] = Challenge, ["salt"] = Salt },
        });
        var identify = await ReadAsync(socket, buffer);
        if ((string?)identify?["d"]?["authentication"] != Hash(Hash(password + Salt) + Challenge))
        {
            RefusedPasswords++;
            await socket.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", CancellationToken.None);
            return;
        }
        await SendAsync(socket, 2, new JsonObject { ["negotiatedRpcVersion"] = 1 });
        _client = socket;
        while (await ReadAsync(socket, buffer) is { } message) await AnswerAsync(socket, message["d"]!);
        _client = null;
    }

    private async Task AnswerAsync(WebSocket socket, JsonNode request)
    {
        var (code, comment, data) = (100, (string?)null, (JsonObject?)null);
        switch ((string)request["requestType"]!)
        {
            case var _ when _requestsBeforeReady > 0:
                _requestsBeforeReady--;
                (code, comment) = (207, "OBS is not ready to perform the request.");
                break;
            case "GetSceneList":
                data = new JsonObject { ["currentProgramSceneName"] = ActiveScene, ["scenes"] = DescribeScenes() };
                break;
            case "SetCurrentProgramScene":
                var wanted = request["requestData"]!;
                var scene = _scenes.FirstOrDefault(name => name == (string?)wanted["sceneName"] || IdOf(name) == (string?)wanted["sceneUuid"]);
                if (scene is null) (code, comment) = (600, "No source was found.");
                else await SwitchAsync(scene);
                break;
        }
        var response = new JsonObject
        {
            ["requestType"] = (string)request["requestType"]!, ["requestId"] = (string)request["requestId"]!,
            ["requestStatus"] = new JsonObject { ["result"] = code == 100, ["code"] = code, ["comment"] = comment },
        };
        if (data is not null) response["responseData"] = data;
        await SendAsync(socket, 7, response);
    }

    private JsonArray DescribeScenes() =>
        [.. _scenes.AsEnumerable().Reverse().Select((name, index) =>
        {
            var scene = DescribeScene(name);
            scene["sceneIndex"] = index;
            return scene;
        })];

    private JsonObject DescribeScene(string name)
    {
        var scene = new JsonObject { ["sceneName"] = name };
        if (ReportsIds) scene["sceneUuid"] = IdOf(name);
        return scene;
    }

    private string IdOf(string scene) =>
        _ids.TryGetValue(scene, out var id) ? id : _ids[scene] = Guid.NewGuid().ToString();

    private async Task SendEventAsync(string type, JsonObject data)
    {
        if (_client is { } client) await SendAsync(client, 5, new JsonObject { ["eventType"] = type, ["eventIntent"] = 4, ["eventData"] = data });
    }

    private async Task SendAsync(WebSocket socket, int operation, JsonObject data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["op"] = operation, ["d"] = data });
        await _sending.WaitAsync();
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally
        {
            _sending.Release();
        }
    }

    private static async Task<JsonNode?> ReadAsync(WebSocket socket, byte[] buffer)
    {
        try
        {
            var received = await socket.ReceiveAsync(buffer, CancellationToken.None);
            return received.MessageType == WebSocketMessageType.Close ? null : JsonNode.Parse(buffer.AsSpan(0, received.Count));
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            return null;
        }
    }

    private static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
