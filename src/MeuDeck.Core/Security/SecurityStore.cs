using System.Security.Cryptography;
using System.Text;
using MeuDeck.Core.Config;
using MeuDeck.Core.Network;
using MeuDeck.Core.Obs;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Security;

/// <summary>Um celular que já digitou o PIN. Só o hash da chave é guardado, nunca a chave.</summary>
public sealed record PairedDevice(
    string Id, string Name, string TokenHash, DateTimeOffset PairedAt, DateTimeOffset LastSeenAt);

/// <param name="Networks">Opcional para aceitar arquivos de antes da versão 0.2.1.</param>
/// <param name="Obs">Só existe se a pessoa digitar a porta e a senha do OBS.</param>
internal sealed record SecurityState(
    int Version, int Port, string ProtectedPin, IReadOnlyList<PairedDevice> Devices,
    IReadOnlyList<LanNetwork>? Networks = null, ManualObsState? Obs = null);

internal sealed record ManualObsState(int Port, string ProtectedPassword);

/// <summary>PIN, porta, celulares autorizados e redes permitidas, gravados em security.json.</summary>
public sealed class SecurityStore
{
    public const int DefaultPort = 8443;

    private readonly JsonFile<SecurityState> _file;
    private readonly ISecretProtector _protector;
    private readonly Lock _gate = new();
    private SecurityState _state;

    public SecurityStore(string path, ISecretProtector protector, ILogger<SecurityStore> logger)
    {
        _protector = protector;
        _file = new JsonFile<SecurityState>(path, logger);

        _state = _file.Load() ?? new SecurityState(1, DefaultPort, "", []);
        if (TryUnprotect(_state.ProtectedPin) is { } pin && PairingService.IsWellFormed(pin))
        {
            Pin = pin;
            return;
        }
        // Primeira execução, ou arquivo copiado de outro PC: o Windows não abre o PIN antigo.
        Pin = CreatePin();
        Update(state => state with { ProtectedPin = Protect(Pin) });
    }

    public string Pin { get; private set; }

    public int Port => _state.Port;

    public IReadOnlyList<PairedDevice> Devices => _state.Devices;

    public IReadOnlyList<LanNetwork> Networks => _state.Networks ?? [];

    public void SetPort(int port) => Update(state => state with { Port = port });

    public void SetDevices(Func<IReadOnlyList<PairedDevice>, IReadOnlyList<PairedDevice>> change) =>
        Update(state => state with { Devices = change(state.Devices) });

    public void SetNetworks(Func<IReadOnlyList<LanNetwork>, IReadOnlyList<LanNetwork>> change) =>
        Update(state => state with { Networks = change(state.Networks ?? []) });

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
            Pin = CreatePin();
            Update(state => state with { ProtectedPin = Protect(Pin) });
            return Pin;
        }
    }

    private void Update(Func<SecurityState, SecurityState> change)
    {
        lock (_gate)
        {
            var next = change(_state);
            _file.Save(next);
            _state = next;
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
