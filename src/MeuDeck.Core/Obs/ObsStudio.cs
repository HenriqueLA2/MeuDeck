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
    private readonly CancellationTokenSource _stop = new();
    private Task _running = Task.CompletedTask;
    private volatile CancellationTokenSource? _attempt;
    private volatile ObsConnection? _connection;

    public ObsState State { get; private set; } = ObsState.Without(ObsStatus.NotFound);

    public event Action? StateChanged;

    /// <summary>Uma cena mudou de nome no OBS; informa o antigo e o novo.</summary>
    public event Action<string, string>? SceneRenamed;

    public void Start() => _running = Task.Run(RunAsync);

    /// <summary>Tenta de novo agora, por exemplo depois de mudar a porta ou a senha.</summary>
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
                // Mudaram as configurações, ou o app está fechando.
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
            await foreach (var item in connection.Events.ReadAllAsync(cancellation))
            {
                switch (item.Type)
                {
                    case "CurrentProgramSceneChanged":
                        Publish(State with { ActiveScene = Text(item.Data, "sceneName") });
                        break;
                    case "SceneNameChanged":
                        if (Text(item.Data, "oldSceneName") is { } before && Text(item.Data, "sceneName") is { } after)
                            SceneRenamed?.Invoke(before, after);
                        await LoadScenesAsync(connection, cancellation);
                        break;
                    case "SceneListChanged" or "CurrentSceneCollectionChanged":
                        await LoadScenesAsync(connection, cancellation);
                        break;
                }
            }
        }
        finally
        {
            _connection = null;
        }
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
                var answer = await connection.RequestAsync("GetSceneList", null, cancellation);
                var scenes = answer.GetProperty("scenes").EnumerateArray()
                    .Select(scene => new ObsScene(Text(scene, "sceneName")!, Text(scene, "sceneUuid")))
                    .Reverse(); // o OBS devolve de baixo para cima
                Publish(new ObsState(ObsStatus.Connected, [.. scenes], Text(answer, "currentProgramSceneName")));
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
        if (state == State) return;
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
