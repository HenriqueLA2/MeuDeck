using MeuDeck.Core.Actions;
using MeuDeck.Core.Config;
using MeuDeck.Core.Spotify;

namespace MeuDeck.Core.Server;

/// <summary>Tudo o que muda sozinho no painel: a aparência dos botões e a música atual.</summary>
public sealed class LiveState
{
    private readonly ConfigStore _config;
    private readonly IReadOnlyList<IActionHandler> _handlers;
    private readonly ISpotifyPlayer _spotify;

    public LiveState(ConfigStore config, IReadOnlyList<IActionHandler> handlers, ISpotifyPlayer spotify)
    {
        (_config, _handlers, _spotify) = (config, handlers, spotify);
        foreach (var handler in handlers) handler.StateChanged += () => Changed?.Invoke();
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
                if (handler?.GetState(button.Action) is { } state) states[button.Id] = state;
            }
            return states;
        }
    }

    public SpotifyState Spotify => _spotify.State;
}
