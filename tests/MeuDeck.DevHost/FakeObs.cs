using System.Diagnostics;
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
    private readonly Dictionary<string, List<string>> _collections = [];
    private string _collection = "Principal";
    private List<string> _scenes = ["Início", "Jogo", "Câmera"];
    private int _requestsBeforeReady;
    private readonly List<FakeInput> _inputs =
    [
        new("Áudio do desktop", "wasapi_output_capture"), new("Mic/Aux", "wasapi_input_capture"), new("Logotipo", "image_source", HasSound: false),
        new("Captura de jogo", "game_capture"), new("Alertas", "browser_source"), new("Webcam", "dshow_input"),
    ];
    private readonly Dictionary<string, FakeOutput> _outputs = new() { ["Stream"] = new(), ["Record"] = new() };

    public int Port { get; private set; }

    public string ActiveScene { get; private set; } = "Início";

    /// <summary>Durante a transição, o OBS já informa a cena nova a quem pergunta, mas só avisa no fim.</summary>
    public TimeSpan Transition { get; set; }

    public bool ReportsIds { get; set; } = reportsIds;

    /// <summary>Quanto o site de lives leva para aceitar a conexão.</summary>
    public TimeSpan ConnectTime { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>O site de lives não responde: o OBS desiste e mostra um aviso na tela do PC.</summary>
    public bool StreamFails { get; set; }

    /// <summary>O disco está cheio: o OBS aceita o pedido de começar, abre um aviso na tela do PC e não tenta nada.</summary>
    public bool NeverStarts { get; set; }

    /// <summary>Imita uma versão que não atende a pedidos sobre som, live e gravação.</summary>
    public bool OnlyKnowsScenes { get; set; }

    /// <summary>Falso imita versões até a 30.0, que não avisam quando as configurações de uma fonte mudam.</summary>
    public bool ReportsSettings { get; set; } = true;

    /// <summary>Fontes que não estão na cena no ar: o medidor de volume não fala delas.</summary>
    public HashSet<string> OffAir { get; } = [];

    /// <summary>Sem ele, a webcam não manda som nenhum, mas o OBS aceita silenciá-la do mesmo jeito.</summary>
    public bool WebcamHasMicrophone { get; set; }

    /// <summary>Quanto o primeiro som da webcam demora a chegar. Em uma placa de captura, pode ser meio segundo.</summary>
    public TimeSpan SoundDelay { get; set; }

    /// <summary>O medidor de volume está ligado, mandando vinte avisos por segundo.</summary>
    public bool IsMeasuring { get; private set; }

    /// <summary>Quantas vezes perguntaram quais são as fontes.</summary>
    public int InputReadings { get; private set; }

    public bool IsStreaming => _outputs["Stream"].IsActive;

    public bool IsRecording => _outputs["Record"].IsActive;

    public bool IsMuted(string input) => _inputs.Single(candidate => candidate.Name == input).IsMuted;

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
        await SendEventAsync("SceneTransitionStarted", new JsonObject { ["transitionName"] = "Fade" });
        if (Transition == TimeSpan.Zero) await FinishAsync();
        else _ = Task.Delay(Transition).ContinueWith(_ => FinishAsync(), TaskScheduler.Default);

        Task FinishAsync() => SendEventAsync("CurrentProgramSceneChanged", DescribeScene(scene));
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
        return SendSceneListAsync();
    }

    public async Task DeleteAsync(string scene)
    {
        _scenes.Remove(scene);
        if (ActiveScene == scene) await SwitchAsync(_scenes[0]);
        await SendSceneListAsync();
    }

    /// <summary>A mesma cena volta, e para o ar. Mas o OBS 33 avisa, por engano, que a outra é que está nele.</summary>
    public async Task UndoDeleteAsync(string scene)
    {
        var other = ActiveScene;
        _scenes.Add(scene);
        ActiveScene = scene;
        await SendSceneListAsync();
        await SendEventAsync("CurrentProgramSceneChanged", DescribeScene(other));
    }

    /// <summary>Abre outra coleção de cenas. Nesse meio tempo, o OBS recusa os pedidos.</summary>
    public async Task OpenCollectionAsync(string name, params string[] scenesIfNew)
    {
        await SendEventAsync("CurrentSceneCollectionChanging", new JsonObject { ["sceneCollectionName"] = _collection });
        _requestsBeforeReady = 3;
        _collections[_collection] = _scenes;
        _collection = name;
        _scenes = _collections.TryGetValue(name, out var scenes) ? scenes : _collections[name] = [.. scenesIfNew];
        ActiveScene = _scenes[0];
        await SendEventAsync("CurrentSceneCollectionChanged", new JsonObject { ["sceneCollectionName"] = name });
    }

    public async Task MuteAsync(string input, bool isMuted)
    {
        var index = _inputs.FindIndex(candidate => candidate.Name == input);
        _inputs[index] = _inputs[index] with { IsMuted = isMuted };
        var details = DescribeInput(_inputs[index]);
        details["inputMuted"] = isMuted;
        await SendEventAsync("InputMuteStateChanged", details);
    }

    public async Task RenameInputAsync(string before, string after)
    {
        var index = _inputs.FindIndex(candidate => candidate.Name == before);
        _inputs[index] = _inputs[index] with { Name = after };
        var details = DescribeInput(_inputs[index]);
        details["oldInputName"] = before;
        await SendEventAsync("InputNameChanged", details);
    }

    /// <summary>Muda algo nas propriedades de uma fonte.</summary>
    public async Task ChangeSettingAsync(string input, string setting, JsonNode value)
    {
        var changed = _inputs.Single(candidate => candidate.Name == input);
        changed.Settings[setting] = value;
        if (!ReportsSettings) return;
        var details = DescribeInput(changed);
        details["inputSettings"] = changed.Settings.DeepClone();
        await SendEventAsync("InputSettingsChanged", details);
    }

    public Task StartOutputAsync(string kind) => ChangeOutputAsync(kind, isActive: true);

    public Task StopOutputAsync(string kind) => ChangeOutputAsync(kind, isActive: false);

    /// <summary>A internet cai no meio da live. O aviso diz que ela parou, mas quem pergunta fica sabendo que o OBS insiste.</summary>
    public async Task DropStreamAsync()
    {
        _outputs["Stream"].IsReconnecting = true;
        await SendOutputEventAsync("Stream", "RECONNECTING", isActive: false);
    }

    public async Task PauseRecordingAsync()
    {
        _outputs["Record"].Pause();
        await SendOutputEventAsync("Record", "PAUSED", isActive: false);
    }

    /// <summary>Começa a fechar. Versões antigas ainda respondem, enquanto as cenas vão sumindo da memória.</summary>
    public async Task StartClosingAsync()
    {
        await SendEventAsync("ExitStarted", []);
        _scenes = [_scenes[0]];
        await SendSceneListAsync();
    }

    private Task SendSceneListAsync() => SendEventAsync("SceneListChanged", new JsonObject { ["scenes"] = DescribeScenes() });

    /// <summary>Um aviso de outro plugin do OBS, que não interessa ao MeuDeck.</summary>
    public Task SendPluginEventAsync() => SendEventAsync("VendorEvent", new JsonObject { ["vendorName"] = "outro-plugin" });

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
        while (await ReadAsync(socket, buffer) is { } message)
        {
            if ((int)message["op"]! == 3) await ChangeSubscriptionsAsync(socket, (int)message["d"]!["eventSubscriptions"]!);
            else await AnswerAsync(socket, message["d"]!);
        }
        IsMeasuring = false;
        _client = null;
    }

    private async Task ChangeSubscriptionsAsync(WebSocket socket, int subscriptions)
    {
        IsMeasuring = (subscriptions & (1 << 16)) != 0;
        await SendAsync(socket, 2, new JsonObject { ["negotiatedRpcVersion"] = 1 });
        if (IsMeasuring) _ = Task.Run(MeasureAsync);
    }

    private async Task MeasureAsync()
    {
        var time = Stopwatch.StartNew();
        while (IsMeasuring)
        {
            await Task.Delay(50);
            await SendEventAsync("InputVolumeMeters", new JsonObject
            {
                ["inputs"] = new JsonArray([.. _inputs.Where(input => input.HasSound && !OffAir.Contains(input.Name)).Select(input =>
                {
                    var hasLevels = input.Kind.StartsWith("wasapi") || (input.Kind == "dshow_input" && WebcamHasMicrophone && time.Elapsed >= SoundDelay);
                    var level = new JsonObject { ["inputName"] = input.Name };
                    level["inputLevelsMul"] = hasLevels ? new JsonArray(new JsonArray(0, 0, 0), new JsonArray(0, 0, 0)) : new JsonArray();
                    return level;
                })]),
            });
        }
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
            case "GetSceneCollectionList":
                _collections[_collection] = _scenes;
                data = new JsonObject
                {
                    ["currentSceneCollectionName"] = _collection,
                    ["sceneCollections"] = new JsonArray([.. _collections.Keys.Select(name => (JsonNode)name)]),
                };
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
            case var type when !OnlyKnowsScenes && AnswerAboutOutput(type) is { } answer:
                (code, data) = answer;
                break;
            case "GetSpecialInputs" when !OnlyKnowsScenes:
                data = new JsonObject { ["desktop1"] = _inputs[0].Name, ["desktop2"] = null, ["mic1"] = _inputs[1].Name, ["mic2"] = null };
                break;
            case "GetInputList" when !OnlyKnowsScenes:
                InputReadings++;
                data = new JsonObject { ["inputs"] = new JsonArray([.. _inputs.Select(DescribeInput)]) };
                break;
            case "GetInputSettings" when !OnlyKnowsScenes:
                data = new JsonObject
                {
                    ["inputSettings"] = _inputs.Single(candidate => candidate.Name == (string?)request["requestData"]!["inputName"]).Settings.DeepClone(),
                };
                break;
            case "GetInputMute" or "SetInputMute" when !OnlyKnowsScenes:
                var input = _inputs.FirstOrDefault(candidate => candidate.Name == (string?)request["requestData"]!["inputName"]);
                if (input is null) (code, comment) = (600, "No source was found.");
                else if (!input.HasSound) (code, comment) = (604, "The specified input does not support audio.");
                else if ((bool?)request["requestData"]!["inputMuted"] is { } isMuted) await MuteAsync(input.Name, isMuted);
                else data = new JsonObject { ["inputMuted"] = input.IsMuted };
                break;
            default:
                (code, comment) = (204, "Your request type is not valid.");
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

    /// <summary>Nulo se o pedido não é sobre live nem gravação.</summary>
    private (int Code, JsonObject? Data)? AnswerAboutOutput(string request)
    {
        if (_outputs.Keys.FirstOrDefault(request.Contains) is not { } kind) return null;
        var output = _outputs[kind];
        if (request.StartsWith("Get")) return (100, output.Describe());
        var isStart = request.StartsWith("Start");
        if (isStart == output.IsActive) return (isStart ? 500 : 501, null);
        // Como no OBS de verdade: o pedido é aceito na hora, e o resultado vem depois, nos avisos.
        if (!isStart || !NeverStarts) _ = Task.Run(() => ChangeOutputAsync(kind, isStart));
        return (100, null);
    }

    private async Task ChangeOutputAsync(string kind, bool isActive)
    {
        var output = _outputs[kind];
        await SendOutputEventAsync(kind, isActive ? "STARTING" : "STOPPING", isActive: false);
        await Task.Delay(ConnectTime);
        var works = !isActive || kind != "Stream" || !StreamFails;
        output.Set(isActive && works);
        await SendOutputEventAsync(kind, output.IsActive ? "STARTED" : "STOPPED", output.IsActive);
    }

    private Task SendOutputEventAsync(string kind, string state, bool isActive) => SendEventAsync(
        $"{kind}StateChanged", new JsonObject { ["outputActive"] = isActive, ["outputState"] = $"OBS_WEBSOCKET_OUTPUT_{state}" });

    private JsonObject DescribeInput(FakeInput input)
    {
        var description = new JsonObject { ["inputName"] = input.Name, ["inputKind"] = input.Kind, ["unversionedInputKind"] = input.Kind };
        if (ReportsIds) description["inputUuid"] = input.Id;
        return description;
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

    /// <param name="HasSound">O tipo da fonte pode ter som: é só isso que o OBS confere antes de aceitar silenciá-la.</param>
    private sealed record FakeInput(string Name, string Kind, bool HasSound = true, bool IsMuted = false)
    {
        public string Id { get; } = Guid.NewGuid().ToString();

        /// <summary>Só o que não está de fábrica, como no OBS de verdade.</summary>
        public JsonObject Settings { get; } = [];
    }

    private sealed class FakeOutput
    {
        private readonly Stopwatch _time = new();

        public bool IsActive { get; private set; }

        public bool IsReconnecting { get; set; }

        public void Set(bool isActive)
        {
            (IsActive, IsReconnecting) = (isActive, false);
            if (isActive) _time.Restart();
            else _time.Reset();
        }

        public void Pause() => _time.Stop();

        public JsonObject Describe() => new()
        {
            ["outputActive"] = IsActive, ["outputReconnecting"] = IsReconnecting, ["outputPaused"] = IsActive && !_time.IsRunning,
            ["outputDuration"] = _time.ElapsedMilliseconds, ["outputTimecode"] = "00:00:00.000",
        };
    }

    private static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
