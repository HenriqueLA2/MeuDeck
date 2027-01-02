using System.Security.Cryptography;
using System.Text;
using MeuDeck.Core.Config;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MeuDeck.Core.Security;

/// <summary>Um celular que já digitou o PIN. Só o hash da chave é guardado, nunca a chave.</summary>
/// <param name="Route">Por onde ele chega ao PC, se já conectou desde a versão 1.1.0.</param>
public sealed record PairedDevice(
    string Id, string Name, string TokenHash, DateTimeOffset PairedAt, DateTimeOffset LastSeenAt, PhoneRoute? Route = null);

/// <param name="Networks">Opcional para aceitar arquivos de antes da versão 0.2.1.</param>
/// <param name="Obs">Só existe se a pessoa digitar a porta e a senha do OBS.</param>
/// <param name="AskedNetworks">Redes em que a pessoa já foi convidada a usar o MeuDeck, para não insistir.</param>
internal sealed record SecurityState(
    int Version, int Port, string ProtectedPin, IReadOnlyList<PairedDevice> Devices,
    IReadOnlyList<LanNetwork>? Networks = null, ManualObsState? Obs = null, IReadOnlyList<string>? AskedNetworks = null);

internal sealed record ManualObsState(int Port, string ProtectedPassword);

/// <summary>
/// PIN, porta, celulares autorizados e redes permitidas, gravados em security.json.
/// <para>
/// O que vale é o que está na memória. Com o disco cheio, um celular removido perde o acesso na mesma hora, um
/// novo consegue entrar, e a gravação é tentada de novo até dar certo.
/// </para>
/// </summary>
public sealed class SecurityStore : IDisposable
{
    public const int DefaultPort = 8443;
    private const int CurrentVersion = 1;
    private static readonly TimeSpan SaveRetry = TimeSpan.FromSeconds(30);

    private readonly JsonFile<SecurityState> _file;
    private readonly ISecretProtector _protector;
    private readonly ILogger _logger;
    private readonly ITimer _retry;
    private readonly Lock _gate = new();
    private SecurityState _state;

    public SecurityStore(string path, ISecretProtector protector, TimeProvider time, ILogger<SecurityStore> logger)
    {
        (_protector, _logger) = (protector, logger);
        _file = new JsonFile<SecurityState>(path, CurrentVersion, logger);
        _retry = time.CreateTimer(_ => SaveAgain(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        _state = _file.Load() ?? new SecurityState(CurrentVersion, DefaultPort, "", []);
        if (TryUnprotect(_state.ProtectedPin) is { } pin && PairingService.IsWellFormed(pin))
        {
            Pin = pin;
            return;
        }
        // Primeira execução, ou arquivo copiado de outro PC: o Windows não abre o PIN antigo.
        Pin = CreatePin();
        Update(state => state with { ProtectedPin = Protect(Pin) });
    }

    /// <inheritdoc cref="DeckRuntime.CheckData"/>
    internal static void CheckData(string path) =>
        new JsonFile<SecurityState>(path, CurrentVersion, NullLogger.Instance).RefuseNewer();

    /// <summary>O que se perdeu ao abrir o arquivo, em uma frase para a pessoa, ou nulo.</summary>
    public string? Loss => _file.Loss;

    /// <summary>Falso enquanto alguma mudança só está na memória, porque o disco não aceitou.</summary>
    public bool IsSaved { get; private set; } = true;

    /// <summary>O disco passou a recusar as mudanças. Avisa uma vez, até voltar a dar certo.</summary>
    public event Action? SaveFailed;

    public string Pin { get; private set; }

    public int Port => _state.Port;

    public IReadOnlyList<PairedDevice> Devices => _state.Devices;

    public IReadOnlyList<LanNetwork> Networks => _state.Networks ?? [];

    public void SetPort(int port) => Update(state => state with { Port = port });

    public void SetDevices(Func<IReadOnlyList<PairedDevice>, IReadOnlyList<PairedDevice>> change) =>
        Update(state => state with { Devices = change(state.Devices) });

    public void SetNetworks(Func<IReadOnlyList<LanNetwork>, IReadOnlyList<LanNetwork>> change) =>
        Update(state => state with { Networks = change(state.Networks ?? []) });

    public IReadOnlyList<string> AskedNetworks => _state.AskedNetworks ?? [];

    public void SetAskedNetworks(IReadOnlyList<string> networks) => Update(state => state with { AskedNetworks = networks });

    /// <summary>Porta e senha do OBS digitadas pela pessoa, ou nulo.</summary>
    public ObsSettings.Ready? ManualObs =>
        _state.Obs is { } obs && TryUnprotect(obs.ProtectedPassword) is { } password
            ? new ObsSettings.Ready(obs.Port, password.Length > 0 ? password : null)
            : null;

    public void SetManualObs(ObsSettings.Ready? settings) => Update(state => state with
    {
        Obs = settings is null ? null : new ManualObsState(settings.Port, Protect(settings.Password ?? "")),
    });

    public string RenewPin()
    {
        lock (_gate)
        {
            var old = Pin;
            while (Pin == old) Pin = CreatePin();
            Update(state => state with { ProtectedPin = Protect(Pin) });
            return Pin;
        }
    }

    /// <summary>Última chance de guardar o que o disco recusou antes.</summary>
    public void Dispose()
    {
        _retry.Dispose();
        SaveAgain();
    }

    private void Update(Func<SecurityState, SecurityState> change)
    {
        bool justFailed;
        lock (_gate)
        {
            _state = change(_state);
            var wasSaved = IsSaved;
            Save();
            justFailed = wasSaved && !IsSaved;
        }
        if (justFailed) SaveFailed?.Invoke();
    }

    private void SaveAgain()
    {
        lock (_gate)
        {
            if (!IsSaved) Save();
        }
    }

    private void Save()
    {
        try
        {
            _file.Save(_state);
            if (!IsSaved) _logger.LogInformation("Mudanças pendentes guardadas.");
            IsSaved = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (IsSaved) _logger.LogError(ex, "Não foi possível guardar PIN, celulares e redes. A mudança vale, e a gravação será tentada de novo.");
            IsSaved = false;
            Retry();
        }
    }

    private void Retry()
    {
        try
        {
            _retry.Change(SaveRetry, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // O app está fechando: não há mais outra vez.
        }
    }

    private static string CreatePin() => RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");

    private string Protect(string text) => Convert.ToBase64String(_protector.Protect(Encoding.UTF8.GetBytes(text)));

    /// <summary>Nulo se o texto veio de outro PC ou de outra conta, que este Windows não abre.</summary>
    private string? TryUnprotect(string text)
    {
        if (text.Length == 0) return null;
        try
        {
            return Encoding.UTF8.GetString(_protector.Unprotect(Convert.FromBase64String(text)));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
