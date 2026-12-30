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

/// <param name="Scenes">Na mesma ordem da lista de cenas do OBS.</param>
/// <param name="ActiveScene">Nome da cena no ar. Dentro do OBS, os nomes não se repetem.</param>
/// <param name="Collection">Coleção de cenas aberta no OBS.</param>
/// <param name="IsOnlyCollection">Não há outra coleção em que uma cena que falta na lista possa estar.</param>
public sealed record ObsState(
    ObsStatus Status, IReadOnlyList<ObsScene> Scenes, string? ActiveScene, string? Collection = null, bool IsOnlyCollection = false)
{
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

    /// <summary>A cena de um botão. Se ela foi apagada e recriada no OBS, vale a que tem o mesmo nome.</summary>
    public ObsScene? Find(ObsSceneAction action) =>
        Scenes.FirstOrDefault(scene => action.SceneId is not null && scene.Id == action.SceneId)
        ?? Scenes.FirstOrDefault(scene => scene.Name == action.Scene);

    /// <summary>A cena de um botão foi apagada, e não só está em outra coleção. Na dúvida, responde que não.</summary>
    public bool IsDeleted(ObsSceneAction action) =>
        Status == ObsStatus.Connected && Find(action) is null
        && (IsOnlyCollection || (Collection is not null && Collection == action.Collection));

    public bool Equals(ObsState? other) =>
        other is not null && Status == other.Status && ActiveScene == other.ActiveScene && Collection == other.Collection
        && IsOnlyCollection == other.IsOnlyCollection && Scenes.SequenceEqual(other.Scenes);

    public override int GetHashCode() => HashCode.Combine(Status, ActiveScene, Scenes.Count);
}
