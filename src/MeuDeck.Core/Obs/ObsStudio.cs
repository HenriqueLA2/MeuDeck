using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text.Json;
using MeuDeck.Core.Config;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Obs;

/// <summary>
/// Acompanha o OBS deste PC: conecta quando ele abre, reconecta quando volta e mantém a lista de
/// cenas e a cena no ar.
/// </summary>
/// <param name="retryDelay">De quanto em quanto tempo procurar o OBS enquanto ele não responde.</param>
public sealed class ObsStudio(Func<ObsSettings> readSettings, TimeSpan retryDelay, ILogger<ObsStudio> logger) : IAsyncDisposable
{
    /// <summary>Com a senha recusada, quantas esperas até insistir com a mesma.</summary>
    private const int DelaysAfterRefusal = 10;

    /// <summary>Quanto escutar uma fonte. Uma placa de captura pode mandar o som em pedaços de meio segundo.</summary>
    private static readonly TimeSpan ListenTime = TimeSpan.FromSeconds(0.8);

    /// <summary>O que é preciso ler de novo no OBS.</summary>
    [Flags]
    private enum News
    {
        None = 0,
        Scenes = 1,
        Inputs = 2,
        Stream = 4,
        Recording = 8,
        All = Scenes | Inputs | Stream | Recording,
    }

    /// <summary>Terminar de abrir costuma ser questão de instantes: pergunta mais vezes.</summary>
    private readonly TimeSpan _readyDelay = retryDelay / 10;
    /// <summary>Quanto tempo sem novidades antes de conferir as cenas.</summary>
    private readonly TimeSpan _settleDelay = retryDelay / 3;
    private readonly CancellationTokenSource _stop = new();
    private Task _running = Task.CompletedTask;
    private volatile CancellationTokenSource? _attempt;
    private volatile ObsConnection? _connection;
    /// <summary>Pediram para começar de novo, e a resposta ainda não chegou.</summary>
    private bool _isRestarting;

    public ObsState State { get; private set; } = ObsState.Without(ObsStatus.NotFound);

    public event Action? StateChanged;

    /// <summary>Uma cena mudou de nome no OBS; informa o antigo e o novo.</summary>
    public event Action<string, string>? SceneRenamed;

    /// <summary>
    /// As cenas foram relidas depois de um tempo sem novidades. Até aqui, uma cena que falta podia ser só
    /// uma mudança no meio do caminho.
    /// </summary>
    public event Action? ScenesSettled;

    public void Start() => _running = Task.Run(RunAsync);

    /// <summary>
    /// Começa de novo agora, por exemplo depois de mudar a porta ou a senha. <see cref="StateChanged"/> acontece mesmo
    /// que o OBS responda o mesmo de antes: quem ouve pode ter mudado, como um painel que veio de uma cópia.
    /// </summary>
    public void Reconnect()
    {
        try
        {
            _attempt?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A tentativa acabou de terminar; a próxima já começa em seguida.
        }
    }

    /// <exception cref="ObsRequestException">O OBS recusou a troca.</exception>
    /// <exception cref="WebSocketException">O OBS não está conectado.</exception>
    /// <exception cref="TimeoutException">O OBS não respondeu.</exception>
    public Task SwitchSceneAsync(ObsScene scene, CancellationToken cancellation) =>
        RequestAsync("SetCurrentProgramScene", scene.Id is null ? new { sceneName = scene.Name } : new { sceneUuid = scene.Id }, cancellation);

    /// <summary>
    /// Pede para começar ou encerrar a live ou a gravação. O OBS aceita na hora e só depois descobre se consegue: o
    /// resultado aparece em <see cref="State"/>.
    /// </summary>
    /// <inheritdoc cref="SwitchSceneAsync" path="/exception"/>
    public Task SetOutputAsync(ObsOutputKind output, bool isOn, CancellationToken cancellation) =>
        RequestAsync($"{(isOn ? "Start" : "Stop")}{(output == ObsOutputKind.Stream ? "Stream" : "Record")}", null, cancellation);

    /// <inheritdoc cref="SwitchSceneAsync" path="/exception"/>
    public Task SetMutedAsync(ObsInput input, bool isMuted, CancellationToken cancellation) =>
        RequestAsync("SetInputMute", new { inputName = input.Name, inputMuted = isMuted }, cancellation);

    /// <summary>
    /// Pergunta de novo se o som de uma fonte está separado. Até a versão 30.0, o OBS não avisa quando isso muda.
    /// </summary>
    /// <inheritdoc cref="SwitchSceneAsync" path="/exception"/>
    public async Task<bool> HasSoundAsync(ObsInput input, CancellationToken cancellation) =>
        input.Option is not { } option || option.IsOn(await RequestAsync("GetInputSettings", new { inputName = input.Name }, cancellation));

    /// <summary>
    /// Uma fonte está no ar sem mandar som nenhum, como uma webcam sem microfone. O OBS aceita silenciá-la como qualquer
    /// outra: só escutando dá para saber.
    /// </summary>
    /// <returns>Falso também na dúvida, como com a fonte fora do ar.</returns>
    public async Task<bool> IsSilentAsync(ObsInput input, CancellationToken cancellation)
    {
        try
        {
            return _connection is { } connection && await connection.ListenAsync(input.Name, ListenTime, cancellation) == false;
        }
        catch (WebSocketException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _running;
        _stop.Dispose();
    }

    private async Task<JsonElement> RequestAsync(string type, object? data, CancellationToken cancellation)
    {
        var connection = _connection ?? throw new WebSocketException("O OBS não está conectado.");
        return await connection.RequestAsync(type, data, cancellation);
    }

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _attempt = attempt;
            try
            {
                var settings = readSettings();
                Publish(ObsState.Without(await ConnectAsync(settings, attempt.Token)));
                await WaitAsync(settings, attempt.Token);
            }
            catch (Exception) when (attempt.IsCancellationRequested)
            {
                _isRestarting = true; // ou o app está fechando, e tanto faz
            }
            catch (Exception ex)
            {
                // Ninguém espera por este laço: se ele parasse, as cenas ficariam apagadas até reabrir o app.
                logger.LogError(ex, "Falha ao acompanhar o OBS.");
                await Task.Delay(retryDelay, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            _attempt = null;
        }
    }

    /// <summary>Fica conectado enquanto der e devolve por que não está mais.</summary>
    private async Task<ObsStatus> ConnectAsync(ObsSettings settings, CancellationToken cancellation)
    {
        if (settings is ObsSettings.NotFound) return ObsStatus.NotFound;
        if (settings is not ObsSettings.Ready ready) return ObsStatus.ServerDisabled;
        if (!IsListening(ready.Port)) return ObsStatus.Closed;
        try
        {
            await using var connection = await ObsConnection.OpenAsync(ready.Port, ready.Password, cancellation);
            await FollowAsync(connection, cancellation);
        }
        catch (ObsPasswordException)
        {
            return ObsStatus.WrongPassword;
        }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            // Com o OBS fechado isto se repete a cada tentativa: registra só a mudança.
            if (State.Status != ObsStatus.Closed) LogFailure(ex);
        }
        return ObsStatus.Closed;
    }

    /// <summary>
    /// O OBS passa a maior parte do dia fechado. Perguntar ao sistema sai bem mais barato que tentar conectar
    /// e tratar a recusa a cada poucos segundos.
    /// </summary>
    private static bool IsListening(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(listener => listener.Port == port);
        }
        catch (NetworkInformationException)
        {
            return true; // sem a resposta do sistema, resta tentar
        }
    }

    /// <summary>
    /// Espera a próxima tentativa. Com a senha recusada, insiste pouco enquanto nada mudar: o OBS pode
    /// estar configurado para mostrar um aviso na tela a cada erro.
    /// </summary>
    private async Task WaitAsync(ObsSettings tried, CancellationToken cancellation)
    {
        var delays = State.Status == ObsStatus.WrongPassword ? DelaysAfterRefusal : 1;
        for (var i = 0; i < delays && readSettings() == tried; i++) await Task.Delay(retryDelay, cancellation);
    }

    private async Task FollowAsync(ObsConnection connection, CancellationToken cancellation)
    {
        _connection = connection;
        try
        {
            await LoadAsync(connection, News.All, cancellation);
            var quiet = Stopwatch.StartNew(); // desde a última novidade sobre as cenas
            var isSettled = false;
            var isUnstable = false; // trocando de coleção ou fechando
            var arrival = connection.Events.WaitToReadAsync(cancellation).AsTask();
            while (true)
            {
                if (!isSettled && !isUnstable && !await CompletesWithinAsync(arrival, _settleDelay - quiet.Elapsed, cancellation))
                {
                    await LoadAsync(connection, News.Scenes, cancellation);
                    if (connection.Events.TryPeek(out _)) continue; // pode ser o começo de uma troca de coleção
                    isSettled = true;
                    ScenesSettled?.Invoke();
                    continue;
                }
                if (!await arrival) return;
                // Uma troca de coleção gera dezenas de avisos seguidos: lê de novo uma vez só, depois do último.
                var news = News.None;
                while (connection.Events.TryRead(out var item))
                {
                    isUnstable = item.Type switch
                    {
                        "CurrentSceneCollectionChanging" or "ExitStarted" => true,
                        "CurrentSceneCollectionChanged" => false,
                        _ => isUnstable,
                    };
                    news |= Hear(item);
                }
                if (news != News.None) await LoadAsync(connection, news, cancellation);
                if (news.HasFlag(News.Scenes))
                {
                    isSettled = false;
                    quiet.Restart();
                }
                arrival = connection.Events.WaitToReadAsync(cancellation).AsTask();
            }
        }
        finally
        {
            _connection = null;
        }
    }

    private static async Task<bool> CompletesWithinAsync(Task task, TimeSpan time, CancellationToken cancellation)
    {
        if (!task.IsCompleted && time > TimeSpan.Zero) await Task.WhenAny(task, Task.Delay(time, cancellation));
        return task.IsCompleted;
    }

    /// <summary>
    /// Recebe um aviso e diz o que precisa ser lido de novo. Ele só conta que algo mudou; o que vale é o que o OBS
    /// responde em seguida. O aviso da cena no ar, por exemplo, chega no fim da transição, que pode levar segundos, e
    /// ao desfazer uma exclusão ele informa a cena errada.
    /// </summary>
    private News Hear(ObsEvent item)
    {
        switch (item.Type)
        {
            case "SceneNameChanged":
                if (Text(item.Data, "oldSceneName") is { } before && Text(item.Data, "sceneName") is { } after)
                    SceneRenamed?.Invoke(before, after);
                return News.Scenes;
            case "CurrentSceneCollectionChanged":
                return News.Scenes | News.Inputs;
            case "SceneTransitionStarted" or "CurrentProgramSceneChanged" or "SceneListChanged" or "SceneCollectionListChanged":
                return News.Scenes;
            case "InputCreated" or "InputRemoved" or "InputNameChanged" or "InputMuteStateChanged":
                return News.Inputs;
            case "InputSettingsChanged":
                // Há fontes que mudam a cada segundo, como um relógio. Só interessa a opção que separa o som.
                var changed = State.Inputs.FirstOrDefault(input => input.Name == Text(item.Data, "inputName"));
                return changed?.Option is { } option && option.IsOn(item.Data) != changed.HasSound ? News.Inputs : News.None;
            case "StreamStateChanged":
                if (PhaseIn(item) is not { } streaming) return News.Stream;
                Publish(State with { Stream = new ObsOutput(streaming) });
                return News.None;
            case "RecordStateChanged":
                if (PhaseIn(item) is not { } recording) return News.Recording;
                Publish(State with { Recording = new ObsOutput(recording) });
                return News.None;
            default:
                return News.None;
        }
    }

    /// <summary>As fases curtas, que só aparecem no aviso. Nas outras, falta perguntar há quanto tempo está em andamento.</summary>
    private static ObsOutputPhase? PhaseIn(ObsEvent item) => Text(item.Data, "outputState") switch
    {
        "OBS_WEBSOCKET_OUTPUT_STARTING" => ObsOutputPhase.Starting,
        "OBS_WEBSOCKET_OUTPUT_STOPPING" => ObsOutputPhase.Stopping,
        "OBS_WEBSOCKET_OUTPUT_STOPPED" => ObsOutputPhase.Stopped,
        _ => null,
    };

    /// <summary>
    /// Lê o que mudou assim que o OBS deixar. Ele não avisa quando termina de abrir: desistir na primeira recusa
    /// deixaria o painel sem cenas até a próxima mudança na lista.
    /// </summary>
    private async Task LoadAsync(ObsConnection connection, News news, CancellationToken cancellation)
    {
        while (true)
        {
            try
            {
                var state = news.HasFlag(News.Scenes) ? await ReadScenesAsync(connection, cancellation) : State;
                if (news.HasFlag(News.Inputs)) state = state with { Inputs = await ReadInputsAsync(connection, cancellation) };
                if (news.HasFlag(News.Stream)) state = state with { Stream = await ReadOutputAsync(connection, "GetStreamStatus", cancellation) };
                if (news.HasFlag(News.Recording)) state = state with { Recording = await ReadOutputAsync(connection, "GetRecordStatus", cancellation) };
                Publish(state);
                return;
            }
            catch (ObsRequestException ex) when (ex.IsNotReady)
            {
                await Task.Delay(_readyDelay, cancellation);
            }
        }
    }

    private async Task<ObsState> ReadScenesAsync(ObsConnection connection, CancellationToken cancellation)
    {
        while (true)
        {
            var collections = await connection.RequestAsync("GetSceneCollectionList", null, cancellation);
            var answer = await connection.RequestAsync("GetSceneList", null, cancellation);
            var scenes = answer.GetProperty("scenes").EnumerateArray()
                .Select(scene => new ObsScene(Text(scene, "sceneName")!, Text(scene, "sceneUuid")))
                .Reverse(); // o OBS devolve de baixo para cima

            // As cenas são mesmo desta coleção, e não da seguinte?
            var collection = Text(collections, "currentSceneCollectionName");
            var again = await connection.RequestAsync("GetSceneCollectionList", null, cancellation);
            if (Text(again, "currentSceneCollectionName") != collection) continue;

            return State with
            {
                Status = ObsStatus.Connected, Scenes = [.. scenes], ActiveScene = Text(answer, "currentProgramSceneName"), Collection = collection,
                IsOnlyCollection = collections.GetProperty("sceneCollections").GetArrayLength() == 1,
            };
        }
    }

    private static async Task<IReadOnlyList<ObsInput>> ReadInputsAsync(ObsConnection connection, CancellationToken cancellation)
    {
        var special = await TryRequestAsync(connection, "GetSpecialInputs", null, cancellation);
        string[] microphones = [.. new[] { "mic1", "mic2", "mic3", "mic4" }.Select(slot => Text(special, slot)).OfType<string>()];
        string[] desktops = [.. new[] { "desktop1", "desktop2" }.Select(slot => Text(special, slot)).OfType<string>()];
        var answer = await TryRequestAsync(connection, "GetInputList", null, cancellation);
        if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("inputs", out var all)) return [];

        List<ObsInput> inputs = [];
        foreach (var input in all.EnumerateArray())
        {
            if (Text(input, "inputName") is not { } name) continue;
            var mute = await TryRequestAsync(connection, "GetInputMute", new { inputName = name }, cancellation);
            if (Flag(mute, "inputMuted") is not { } isMuted) continue; // não tem som, como uma imagem, ou acabou de ser apagada
            var kind = Text(input, "unversionedInputKind") ?? "";
            var sound = microphones.Contains(name) ? ObsSound.Microphone : desktops.Contains(name) ? ObsSound.Desktop : SoundOf(kind);
            var option = ObsSoundOption.Of(kind);
            var hasSound = option is null
                || option.IsOn(await TryRequestAsync(connection, "GetInputSettings", new { inputName = name }, cancellation));
            inputs.Add(new ObsInput(name, Text(input, "inputUuid"), isMuted, sound, option, hasSound));
        }
        return [.. inputs.OrderByDescending(input => input.Sound == ObsSound.Microphone)];
    }

    private static ObsSound SoundOf(string kind) => kind switch
    {
        "game_capture" or "window_capture" or "wasapi_process_output_capture" => ObsSound.Program,
        "browser_source" or "ffmpeg_source" or "vlc_source" => ObsSound.Media,
        _ when kind.EndsWith("input_capture") => ObsSound.Microphone,
        _ when kind.EndsWith("output_capture") => ObsSound.Media,
        _ => ObsSound.Uncertain,
    };

    private static async Task<ObsOutput> ReadOutputAsync(ObsConnection connection, string request, CancellationToken cancellation)
    {
        var answer = await TryRequestAsync(connection, request, null, cancellation);
        if (Flag(answer, "outputActive") != true) return ObsOutput.Stopped;
        var time = answer.TryGetProperty("outputDuration", out var duration) ? (long)duration.GetDouble() : 0;
        return new ObsOutput(
            ObsOutputPhase.Running, Flag(answer, "outputReconnecting") == true, Flag(answer, "outputPaused") == true, time, Environment.TickCount64);
    }

    /// <summary>Um pedido que o OBS pode recusar sem prejuízo: as cenas não dependem dele.</summary>
    /// <returns>Um valor vazio se ele recusou.</returns>
    private static async Task<JsonElement> TryRequestAsync(ObsConnection connection, string type, object? data, CancellationToken cancellation)
    {
        try
        {
            return await connection.RequestAsync(type, data, cancellation);
        }
        catch (ObsRequestException ex) when (!ex.IsNotReady)
        {
            return default;
        }
    }

    private void Publish(ObsState state)
    {
        if (state == State && !_isRestarting) return;
        _isRestarting = false;
        if (state.Status != State.Status) logger.LogInformation("OBS {Situacao}.", state.Description);
        State = state;
        StateChanged?.Invoke();
    }

    private void LogFailure(Exception failure)
    {
        if (failure is WebSocketException or TimeoutException)
            logger.LogInformation("O OBS não está respondendo: {Motivo}", failure.Message);
        else
            logger.LogError(failure, "Falha na conversa com o OBS.");
    }

    private static string? Text(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static bool? Flag(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value) ? value.GetBoolean() : null;
}
