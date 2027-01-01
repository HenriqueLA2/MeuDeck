using System.Text.Json;
using MeuDeck.Core.Config;

namespace MeuDeck.Core.Obs;

public enum ObsStatus
{
    /// <summary>O OBS não foi encontrado neste PC.</summary>
    NotFound,
    /// <summary>O OBS existe, mas com o servidor WebSocket desligado nas configurações dele.</summary>
    ServerDisabled,
    WrongPassword,
    /// <summary>O OBS não responde, normalmente porque está fechado.</summary>
    Closed,
    Connected,
}

/// <param name="Id">Identificador que sobrevive a renomeações. Só versões mais novas do OBS informam.</param>
public sealed record ObsScene(string Name, string? Id = null);

/// <summary>De onde vem o som de uma fonte do OBS.</summary>
public enum ObsSound
{
    Microphone,
    /// <summary>O "Áudio do desktop", que traz tudo o que toca no PC.</summary>
    Desktop,
    /// <summary>Um programa só, como um jogo. O som dele também sai pelo <see cref="Desktop"/>.</summary>
    Program,
    /// <summary>Um vídeo, um navegador ou outra fonte que com certeza tem som.</summary>
    Media,
    /// <summary>Depende do aparelho: uma webcam, por exemplo, pode não ter microfone.</summary>
    Uncertain,
}

/// <summary>
/// O que separa o som de uma fonte do resto do PC, nas propriedades dela. Vem desligado. Sem isso, o OBS aceita
/// silenciar a fonte e responde que deu certo, mas não há som nenhum ali.
/// </summary>
/// <param name="Setting">Como o OBS guarda a opção.</param>
/// <param name="Label">Como ela aparece na tela dele.</param>
public sealed record ObsSoundOption(string Setting, string Label)
{
    private static readonly ObsSoundOption Capture = new("capture_audio", "Captura de áudio");
    private static readonly ObsSoundOption Browser = new("reroute_audio", "Controlar áudio via OBS");

    /// <summary>Nulo se o som desse tipo de fonte sempre passa pelo OBS.</summary>
    public static ObsSoundOption? Of(string kind) => kind switch
    {
        "game_capture" or "window_capture" => Capture,
        "browser_source" => Browser,
        _ => null,
    };

    /// <param name="answer">Uma resposta ou um aviso do OBS com as configurações da fonte. Ele omite as que estão de fábrica.</param>
    public bool IsOn(JsonElement answer) =>
        answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("inputSettings", out var settings)
        && settings.TryGetProperty(Setting, out var value) && value.ValueKind == JsonValueKind.True;
}

/// <summary>Uma fonte que o OBS aceita silenciar.</summary>
/// <param name="Id">Identificador que sobrevive a renomeações. Só versões mais novas do OBS informam.</param>
/// <param name="Option">O que separa o som dela. Nulo se ela não precisa disso.</param>
/// <param name="HasSound">Falso se <paramref name="Option"/> está desligada: não há o que silenciar.</param>
public sealed record ObsInput(
    string Name, string? Id, bool IsMuted, ObsSound Sound = ObsSound.Media, ObsSoundOption? Option = null, bool HasSound = true);

public enum ObsOutputPhase
{
    Stopped,
    Starting,
    Running,
    Stopping,
}

/// <summary>Em que pé está a live ou a gravação.</summary>
/// <param name="IsReconnecting">A conexão da live caiu, e o OBS está tentando voltar.</param>
/// <param name="Time">Quanto já tinha durado, em milissegundos, quando o OBS respondeu.</param>
/// <param name="ReadAt">Quando ele respondeu, pelo relógio de <see cref="Environment.TickCount64"/>.</param>
public sealed record ObsOutput(ObsOutputPhase Phase, bool IsReconnecting = false, bool IsPaused = false, long Time = 0, long ReadAt = 0)
{
    public static ObsOutput Stopped { get; } = new(ObsOutputPhase.Stopped);

    public bool IsRunning => Phase == ObsOutputPhase.Running;

    /// <summary>Duração até agora, em milissegundos. Não anda durante uma pausa.</summary>
    public long Elapsed => IsPaused ? Time : Time + Environment.TickCount64 - ReadAt;
}

/// <param name="Scenes">Na mesma ordem da lista de cenas do OBS.</param>
/// <param name="ActiveScene">Nome da cena no ar. Dentro do OBS, os nomes não se repetem.</param>
/// <param name="Collection">Coleção de cenas aberta no OBS.</param>
/// <param name="IsOnlyCollection">Não há outra coleção em que uma cena que falta na lista possa estar.</param>
public sealed record ObsState(
    ObsStatus Status, IReadOnlyList<ObsScene> Scenes, string? ActiveScene, string? Collection = null, bool IsOnlyCollection = false)
{
    /// <summary>As fontes que o OBS aceita silenciar, com os microfones primeiro.</summary>
    public IReadOnlyList<ObsInput> Inputs { get; init; } = [];

    public ObsOutput Stream { get; init; } = ObsOutput.Stopped;

    public ObsOutput Recording { get; init; } = ObsOutput.Stopped;

    public static ObsState Without(ObsStatus status) => new(status, [], null);

    /// <summary>Para o registro e o diagnóstico.</summary>
    public string Description => Status switch
    {
        ObsStatus.Connected => $"conectado, com {Scenes.Count} {(Scenes.Count == 1 ? "cena" : "cenas")}",
        ObsStatus.Closed => "fechado",
        ObsStatus.ServerDisabled => "com o servidor WebSocket desligado",
        ObsStatus.WrongPassword => "recusou a senha",
        _ => "não encontrado neste PC",
    };

    public ObsOutput OutputOf(ObsOutputKind kind) => kind == ObsOutputKind.Stream ? Stream : Recording;

    /// <summary>A cena de um botão. Se ela foi apagada e recriada no OBS, vale a que tem o mesmo nome.</summary>
    public ObsScene? Find(ObsSceneAction action) =>
        Scenes.FirstOrDefault(scene => action.SceneId is not null && scene.Id == action.SceneId)
        ?? Scenes.FirstOrDefault(scene => scene.Name == action.Scene);

    /// <summary>A entrada de um botão, com o mesmo cuidado.</summary>
    public ObsInput? Find(ObsMuteAction action) =>
        Inputs.FirstOrDefault(input => action.InputId is not null && input.Id == action.InputId)
        ?? Inputs.FirstOrDefault(input => input.Name == action.Input);

    /// <summary>A cena de um botão foi apagada, e não só está em outra coleção. Na dúvida, responde que não.</summary>
    public bool IsDeleted(ObsSceneAction action) =>
        Status == ObsStatus.Connected && Find(action) is null
        && (IsOnlyCollection || (Collection is not null && Collection == action.Collection));

    public bool Equals(ObsState? other) =>
        other is not null && Status == other.Status && ActiveScene == other.ActiveScene && Collection == other.Collection
        && IsOnlyCollection == other.IsOnlyCollection && Stream == other.Stream && Recording == other.Recording
        && Scenes.SequenceEqual(other.Scenes) && Inputs.SequenceEqual(other.Inputs);

    public override int GetHashCode() => HashCode.Combine(Status, ActiveScene, Scenes.Count, Inputs.Count);
}
