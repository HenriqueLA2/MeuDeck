using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Config;

/// <summary>Guarda as páginas e os botões, em memória e em um arquivo.</summary>
public sealed class ConfigStore
{
    private readonly JsonFile<DeckConfig> _file;
    private readonly Lock _gate = new();

    /// <param name="oldPath">
    /// Arquivo das versões até a 1.2. Só é lido na primeira vez e fica como está: a 1.0 apagaria um painel com ações
    /// que ela não conhece, e quem voltar a uma versão antiga encontra o painel que tinha.
    /// </param>
    public ConfigStore(string path, string oldPath, ILogger<ConfigStore> logger)
    {
        _file = new JsonFile<DeckConfig>(path, DeckConfig.CurrentVersion, logger);
        var saved = _file.Load();
        var inherited = saved is null ? new JsonFile<DeckConfig>(oldPath, DeckConfig.CurrentVersion, logger).Load() : null;
        Current = (saved ?? inherited) is { } found ? ConfigUpgrade.Apply(found) : DeckConfig.CreateDefault();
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
