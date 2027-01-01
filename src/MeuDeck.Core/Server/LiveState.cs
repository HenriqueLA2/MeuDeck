using MeuDeck.Core.Actions;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Config;
using MeuDeck.Core.Media;
using MeuDeck.Core.Obs;

namespace MeuDeck.Core.Server;

/// <summary>Tudo o que muda sozinho no painel: a aparência dos botões, o que está tocando e o que está no ar.</summary>
public sealed class LiveState
{
    private readonly ConfigStore _config;
    private readonly IReadOnlyList<IActionHandler> _handlers;
    private readonly MediaRemote _media;
    private readonly ObsStudio _obs;

    public LiveState(ConfigStore config, IReadOnlyList<IActionHandler> handlers, MediaRemote media, ObsStudio obs, OpenApps openApps)
    {
        (_config, _handlers, _media, _obs) = (config, handlers, media, obs);
        media.Changed += () => Changed?.Invoke();
        obs.StateChanged += () => Changed?.Invoke();
        openApps.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>Estado de cada botão, pelo identificador. Botões que nunca mudam ficam de fora.</summary>
    public IReadOnlyDictionary<string, ButtonState> Buttons
    {
        get
        {
            var states = new Dictionary<string, ButtonState>();
            foreach (var button in _config.Current.Pages.SelectMany(page => page.Buttons))
            {
                var handler = _handlers.FirstOrDefault(candidate => candidate.CanHandle(button.Action));
                if (handler?.GetState(button) is { } state) states[button.Id] = state;
            }
            return states;
        }
    }

    public MediaState Media => _media.State;

    public ObsState Obs => _obs.State;
}
