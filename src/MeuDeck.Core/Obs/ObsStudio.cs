using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text.Json;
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
    public async Task SwitchSceneAsync(ObsScene scene, CancellationToken cancellation)
    {
        var connection = _connection ?? throw new WebSocketException("O OBS não está conectado.");
        object target = scene.Id is null ? new { sceneName = scene.Name } : new { sceneUuid = scene.Id };
        await connection.RequestAsync("SetCurrentProgramScene", target, cancellation);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _running;
        _stop.Dispose();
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
            await LoadScenesAsync(connection, cancellation);
            var quiet = Stopwatch.StartNew(); // desde a última novidade sobre as cenas
            var isSettled = false;
            var isUnstable = false; // trocando de coleção ou fechando
            var arrival = connection.Events.WaitToReadAsync(cancellation).AsTask();
            while (true)
            {
                if (!isSettled && !isUnstable && !await CompletesWithinAsync(arrival, _settleDelay - quiet.Elapsed, cancellation))
                {
                    await LoadScenesAsync(connection, cancellation);
                    if (connection.Events.TryPeek(out _)) continue; // pode ser o começo de uma troca de coleção
                    isSettled = true;
                    ScenesSettled?.Invoke();
                    continue;
                }
                if (!await arrival) return;
                while (connection.Events.TryRead(out var item))
                {
                    isUnstable = item.Type switch
                    {
                        "CurrentSceneCollectionChanging" or "ExitStarted" => true,
                        "CurrentSceneCollectionChanged" => false,
                        _ => isUnstable,
                    };
                    if (!await HandleAsync(connection, item, cancellation)) continue;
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
    /// Devolve verdadeiro se o aviso tem a ver com as cenas. Ele só diz que algo mudou; o que vale é o que o
    /// OBS responde em seguida. O aviso da cena no ar, por exemplo, chega no fim da transição, que pode levar
    /// segundos, e ao desfazer uma exclusão ele informa a cena errada.
    /// </summary>
    private async Task<bool> HandleAsync(ObsConnection connection, ObsEvent item, CancellationToken cancellation)
    {
        switch (item.Type)
        {
            case "SceneNameChanged":
                if (Text(item.Data, "oldSceneName") is { } before && Text(item.Data, "sceneName") is { } after)
                    SceneRenamed?.Invoke(before, after);
                break;
            case "SceneTransitionStarted" or "CurrentProgramSceneChanged"
                or "SceneListChanged" or "SceneCollectionListChanged" or "CurrentSceneCollectionChanged":
                break;
            default:
                return false;
        }
        await LoadScenesAsync(connection, cancellation);
        return true;
    }

    /// <summary>
    /// Lê as cenas assim que o OBS deixar. Ele não avisa quando termina de abrir: desistir na primeira
    /// recusa deixaria o painel sem cenas até a próxima mudança na lista.
    /// </summary>
    private async Task LoadScenesAsync(ObsConnection connection, CancellationToken cancellation)
    {
        while (true)
        {
            try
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

                Publish(new ObsState(
                    ObsStatus.Connected, [.. scenes], Text(answer, "currentProgramSceneName"), collection,
                    collections.GetProperty("sceneCollections").GetArrayLength() == 1));
                return;
            }
            catch (ObsRequestException ex) when (ex.IsNotReady)
            {
                await Task.Delay(_readyDelay, cancellation);
            }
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
}
