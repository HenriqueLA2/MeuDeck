using System.Security.Cryptography;
using System.Text;
using MeuDeck.Core.Config;
using MeuDeck.Core.Network;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Security;

/// <summary>Um celular que já digitou o PIN. Só o hash da chave é guardado, nunca a chave.</summary>
public sealed record PairedDevice(
    string Id, string Name, string TokenHash, DateTimeOffset PairedAt, DateTimeOffset LastSeenAt);

/// <param name="Networks">Opcional para aceitar arquivos de antes da versão 0.2.1.</param>
internal sealed record SecurityState(
    int Version, int Port, string ProtectedPin, IReadOnlyList<PairedDevice> Devices,
    IReadOnlyList<LanNetwork>? Networks = null);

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
        if (TryReadPin(_state.ProtectedPin) is { } pin)
        {
            Pin = pin;
            return;
        }
        // Primeira execução, ou arquivo copiado de outro PC: o Windows não abre o PIN antigo.
        Pin = CreatePin();
        Update(state => state with { ProtectedPin = ProtectPin(Pin) });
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

    public string RenewPin()
    {
        lock (_gate)
        {
            Pin = CreatePin();
            Update(state => state with { ProtectedPin = ProtectPin(Pin) });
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

    private string ProtectPin(string pin) =>
        Convert.ToBase64String(_protector.Protect(Encoding.ASCII.GetBytes(pin)));

    private string? TryReadPin(string protectedPin)
    {
        if (protectedPin.Length == 0) return null;
        try
        {
            var pin = Encoding.ASCII.GetString(_protector.Unprotect(Convert.FromBase64String(protectedPin)));
            return PairingService.IsWellFormed(pin) ? pin : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
