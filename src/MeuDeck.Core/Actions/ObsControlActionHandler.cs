using MeuDeck.Core.Config;
using MeuDeck.Core.Obs;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Actions;

/// <summary>Live, gravação e som do OBS.</summary>
public sealed class ObsControlActionHandler(ObsStudio obs, ILogger<ObsControlActionHandler> logger) : ObsActionHandler(obs, logger)
{
    private const string MicrophoneIcon = "mic";
    private const string SoundIcon = "volume";

    /// <summary>Uma gravação dá sinal na hora, ou não dá. Já uma live pode ter o que preparar antes, na internet.</summary>
    private static readonly TimeSpan RecordingSignPatience = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// Quanto esperar, ao todo, para saber se começou: um pouco menos que o limite de uma ação. Conectar a um site de
    /// lives pode levar mais que isto.
    /// </summary>
    private static readonly TimeSpan StartPatience = TimeSpan.FromSeconds(4.5);

    /// <summary>Branca como uma placa de "no ar". Vermelha, ela se perderia entre as do modo YouTube.</summary>
    private static readonly ActionOffer Stream =
        new("obs-stream", new ObsOutputAction(ObsOutputKind.Stream), "Live", "signal", "#e8eaed")
        {
            Label = "Começar ou encerrar a live",
            Note = "Pede um segundo toque, para ninguém entrar ou sair do ar sem querer. No ar, a tecla mostra há quanto tempo.",
        };

    private static readonly ActionOffer Recording =
        new("obs-recording", new ObsOutputAction(ObsOutputKind.Recording), "Gravar", "record", "#f26b21")
        {
            Label = "Começar ou encerrar a gravação",
            Note = "Encerrar pede um segundo toque. Gravando, a tecla mostra há quanto tempo.",
        };

    public override ActionGroup Offers => new(
        "Controles do OBS", [Stream, Recording, .. Obs.State.Inputs.Where(input => input.HasSound).Select(CreateOffer)], Obs.State.Status switch
        {
            ObsStatus.Connected => ExplainMissing(Obs.State.Inputs),
            ObsStatus.Closed => "Abra o OBS no PC para escolher um microfone.",
            _ => Explain(Obs.State.Status),
        });

    public override bool CanHandle(DeckAction action) => action is ObsOutputAction or ObsMuteAction;

    public override ActionOffer Describe(DeckAction action) => action switch
    {
        ObsOutputAction { Output: ObsOutputKind.Stream } => Stream,
        ObsOutputAction => Recording,
        _ => CreateOffer(Obs.State.Find((ObsMuteAction)action) is { } input ? input : Unknown((ObsMuteAction)action)),
    };

    public override ButtonState GetState(DeckButton button) => button.Action is ObsMuteAction mute
        ? DescribeInput(button, Obs.State.Find(mute))
        : DescribeOutput(((ObsOutputAction)button.Action).Output);

    protected override Task<ActionResult> ExecuteAsync(DeckAction action, Press press, ObsState state, CancellationToken cancellation) =>
        action is ObsMuteAction mute
            ? ToggleAsync(mute, state, cancellation)
            : ToggleAsync(((ObsOutputAction)action).Output, press, state, cancellation);

    private async Task<ActionResult> ToggleAsync(ObsMuteAction action, ObsState state, CancellationToken cancellation)
    {
        if (state.Find(action) is not { } input) return Refuse($"\"{action.Input}\" não está no OBS agora.");
        if (!input.HasSound && !await Obs.HasSoundAsync(input, cancellation))
            return Refuse($"O som de \"{input.Name}\" não está separado no OBS. Nas propriedades dela, marque {input.Option!.Label}.");

        await Obs.SetMutedAsync(input, !input.IsMuted, cancellation);
        if (input.IsMuted) return new ActionResult(true);

        // Quem silencia conta com o silêncio. Se ele não veio, é melhor saber agora que no meio da live.
        if (FindDesktopWith(input) is { } desktop)
            return new ActionResult(true, $"\"{input.Name}\" ficou sem som, mas \"{desktop.Name}\" ainda traz o do PC inteiro.");
        if (input.Sound == ObsSound.Uncertain && await Obs.IsSilentAsync(input, cancellation))
            return new ActionResult(true, $"\"{input.Name}\" não manda som para o OBS: não há o que silenciar.");
        return new ActionResult(true);
    }

    private async Task<ActionResult> ToggleAsync(ObsOutputKind output, Press press, ObsState state, CancellationToken cancellation)
    {
        var name = output == ObsOutputKind.Stream ? "a live" : "a gravação";
        switch (state.OutputOf(output).Phase)
        {
            case ObsOutputPhase.Starting:
                return Refuse($"O OBS ainda está começando {name}.");
            case ObsOutputPhase.Stopping:
                return Refuse($"O OBS já está encerrando {name}.");
            case ObsOutputPhase.Running when !press.IsConfirmed:
                return ActionResult.AskAgain($"Toque de novo para encerrar {name}.");
            case ObsOutputPhase.Running:
                await Obs.SetOutputAsync(output, isOn: false, cancellation);
                return new ActionResult(true, output == ObsOutputKind.Stream ? null : "Gravação salva no PC.");
            // Entrar no ar sem querer também sai caro. Uma gravação a mais, só ocupa espaço.
            case ObsOutputPhase.Stopped when output == ObsOutputKind.Stream && !press.IsConfirmed:
                return ActionResult.AskAgain($"Toque de novo para começar {name}.");
            default:
                return await StartAsync(output, name, cancellation);
        }
    }

    /// <summary>O OBS aceita o pedido na hora e só depois descobre se consegue. Espera para dizer à pessoa como ficou.</summary>
    private async Task<ActionResult> StartAsync(ObsOutputKind output, string name, CancellationToken cancellation)
    {
        var sign = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outcome = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Watch()
        {
            var phase = Obs.State.OutputOf(output).Phase;
            if (phase == ObsOutputPhase.Starting) sign.TrySetResult();
            else if (phase == ObsOutputPhase.Running) outcome.TrySetResult(true);
            else if (phase == ObsOutputPhase.Stopped && sign.Task.IsCompleted) outcome.TrySetResult(false);
        }

        Obs.StateChanged += Watch;
        try
        {
            await Obs.SetOutputAsync(output, isOn: true, cancellation);
            var limit = Task.Delay(StartPatience, cancellation);
            await Task.WhenAny(sign.Task, outcome.Task, output == ObsOutputKind.Recording ? Task.Delay(RecordingSignPatience, cancellation) : limit);
            // Com o disco cheio, por exemplo, ele abre um aviso no PC e nem chega a tentar.
            if (!sign.Task.IsCompleted && !outcome.Task.IsCompleted) return Refuse($"O OBS ainda não começou {name}. Veja a tela dele no PC.");
            if (await Task.WhenAny(outcome.Task, limit) != outcome.Task)
                return new ActionResult(true, $"O OBS ainda está começando {name}. Se demorar, veja a tela dele no PC.");
            if (!await outcome.Task) return Refuse($"O OBS não conseguiu começar {name}. Veja o aviso dele no PC.");
            return new ActionResult(true, output == ObsOutputKind.Stream ? "Você está no ar." : null);
        }
        finally
        {
            Obs.StateChanged -= Watch;
        }
    }

    private ButtonState DescribeOutput(ObsOutputKind kind)
    {
        if (Obs.State.Status != ObsStatus.Connected) return new ButtonState { Available = false };
        var output = Obs.State.OutputOf(kind);
        return output.Phase switch
        {
            ObsOutputPhase.Starting => new ButtonState { Active = false, Busy = true, Name = "Começando" },
            ObsOutputPhase.Stopping => new ButtonState { Active = true, Busy = true, Name = "Encerrando" },
            ObsOutputPhase.Running => new ButtonState
            {
                Active = true,
                Name = output.IsReconnecting ? "Reconectando" : output.IsPaused ? "Pausada" : null,
                Elapsed = output.IsReconnecting || output.IsPaused ? null : output.Elapsed,
            },
            _ => new ButtonState { Active = false },
        };
    }

    /// <summary>Com som, a tecla fica acesa. Sem som, apaga e diz que está mudo: falar sozinho em uma live é um clássico.</summary>
    private static ButtonState DescribeInput(DeckButton button, ObsInput? input) => input switch
    {
        null or { HasSound: false } => new ButtonState { Available = false },
        { IsMuted: false } => new ButtonState { Open = true },
        _ => new ButtonState
        {
            Open = false,
            Name = $"{button.Name} (mudo)",
            // Quem escolheu outro desenho para a tecla fica com ele.
            Icon = button.Icon is MicrophoneIcon or SoundIcon ? button.Icon + "-off" : null,
        },
    };

    private ActionOffer CreateOffer(ObsInput input) =>
        new($"obs-mute:{input.Id ?? input.Name}", new ObsMuteAction(input.Name, input.Id),
            // "Mic/Aux", o nome que o OBS dá, diz pouco em uma tecla.
            IsMicrophone(input) && Obs.State.Inputs.Count(IsMicrophone) <= 1 ? "Microfone" : input.Name,
            IsMicrophone(input) ? MicrophoneIcon : SoundIcon, IsMicrophone(input) ? "#1c9cf0" : "#48515e")
        {
            Label = $"Silenciar {input.Name}",
            Note = input switch
            {
                { HasSound: false, Option: { } option } =>
                    $"O som desta fonte não está separado no OBS. Para a tecla funcionar, marque {option.Label} nas propriedades dela.",
                _ when FindDesktopWith(input) is { } desktop =>
                    $"O mesmo som também sai por \"{desktop.Name}\", que traz o do PC inteiro. Para a tecla bastar, deixe-o mudo no OBS.",
                { Sound: ObsSound.Uncertain } => "Só faz diferença se esta fonte mandar som para o OBS. Uma webcam sem microfone não manda.",
                _ => null,
            },
        };

    /// <summary>O "Áudio do desktop", se ele está ligado e também traz o som desta fonte.</summary>
    private ObsInput? FindDesktopWith(ObsInput input) => input.Sound != ObsSound.Program ? null
        : Obs.State.Inputs.FirstOrDefault(other => other is { Sound: ObsSound.Desktop, IsMuted: false });

    /// <summary>Por que uma fonte do OBS não está na lista, e como fazê-la aparecer.</summary>
    private static string? ExplainMissing(IReadOnlyList<ObsInput> inputs)
    {
        var options = inputs.Where(input => !input.HasSound).Select(input => input.Option!.Label).Distinct().ToArray();
        return options.Length == 0 ? null
            : $"Falta alguma fonte? O som dela não está separado no OBS. Nas propriedades dela, marque {string.Join(" ou ", options)}.";
    }

    private static bool IsMicrophone(ObsInput input) => input.Sound == ObsSound.Microphone;

    private static ObsInput Unknown(ObsMuteAction action) => new(action.Input, action.InputId, IsMuted: false);
}
