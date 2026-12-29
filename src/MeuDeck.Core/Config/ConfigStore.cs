using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Config;

/// <summary>Guarda as páginas e os botões em memória e no config.json.</summary>
public sealed class ConfigStore
{
    private readonly JsonFile<DeckConfig> _file;
    private readonly Lock _gate = new();

    public ConfigStore(string path, ILogger<ConfigStore> logger)
    {
        _file = new JsonFile<DeckConfig>(path, logger);
        if (_file.Load() is { } saved)
        {
            Current = saved;
            return;
        }
        Current = DeckConfig.CreateDefault();
        _file.Save(Current);
    }

    public DeckConfig Current { get; private set; }

    public event Action<DeckConfig>? Changed;

    public void Save(DeckConfig config)
    {
        lock (_gate)
        {
            _file.Save(config);
            Current = config;
        }
        Changed?.Invoke(config);
    }
}
