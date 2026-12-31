using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Config;

/// <summary>Guarda as páginas e os botões em memória e no config.json.</summary>
public sealed class ConfigStore
{
    private readonly JsonFile<DeckConfig> _file;
    private readonly Lock _gate = new();

    public ConfigStore(string path, ILogger<ConfigStore> logger)
    {
        _file = new JsonFile<DeckConfig>(path, DeckConfig.CurrentVersion, logger);
        var saved = _file.Load();
        Current = saved is null ? DeckConfig.CreateDefault() : ConfigUpgrade.Apply(saved);
        if (ReferenceEquals(saved, Current)) return;
        try
        {
            _file.Save(Current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Não foi possível guardar o painel ao abrir. Ele vale assim mesmo.");
        }
    }

    public DeckConfig Current { get; private set; }

    /// <summary>O que se perdeu ao abrir o arquivo, em uma frase para a pessoa, ou nulo.</summary>
    public string? Loss => _file.Loss;

    /// <summary>O painel vai mudar, do primeiro para o segundo. Ainda dá para guardar o de antes.</summary>
    public event Action<DeckConfig, DeckConfig>? Changing;

    public event Action<DeckConfig>? Changed;

    public void Save(DeckConfig config) => Update(_ => config);

    /// <summary>
    /// Altera a partir do que está valendo, sem o risco de duas mudanças simultâneas se atropelarem.
    /// Devolver a mesma configuração não grava nada.
    /// </summary>
    public void Update(Func<DeckConfig, DeckConfig> change)
    {
        DeckConfig updated;
        lock (_gate)
        {
            updated = change(Current);
            if (ReferenceEquals(updated, Current)) return;
            Changing?.Invoke(Current, updated);
            _file.Save(updated);
            Current = updated;
        }
        Changed?.Invoke(updated);
    }
}
