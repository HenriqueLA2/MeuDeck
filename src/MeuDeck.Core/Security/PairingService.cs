using System.Security.Cryptography;
using System.Text;
using MeuDeck.Core.Network;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Security;

public abstract record PairingResult
{
    public sealed record Paired(PairedDevice Device, string Token) : PairingResult;

    public sealed record WrongPin(int AttemptsLeft) : PairingResult;

    public sealed record Locked(TimeSpan Wait) : PairingResult;
}

/// <summary>
/// Troca o PIN mostrado no PC pela chave própria do celular.
/// <para>
/// O bloqueio vale para toda a rede, não por endereço: trocar de IP em uma rede doméstica é
/// trivial. Celulares já autorizados não são afetados, porque não usam mais o PIN.
/// </para>
/// </summary>
public sealed class PairingService(
    SecurityStore store, DeviceRegistry devices, TimeProvider time, ILogger<PairingService> logger)
{
    private readonly Lock _gate = new();
    private int _failures;
    private DateTimeOffset _lockedUntil;

    public string Pin => store.Pin;

    /// <summary>Tempo restante de bloqueio, ou zero.</summary>
    public TimeSpan LockedFor
    {
        get
        {
            lock (_gate) return Remaining(time.GetUtcNow());
        }
    }

    public event Action? Changed;

    /// <summary>Um celular novo ganhou acesso ao PC.</summary>
    public event Action<PairedDevice>? Paired;

    /// <summary>Muitos erros seguidos: as tentativas ficam suspensas por este tempo.</summary>
    public event Action<TimeSpan>? LockedOut;

    public static bool IsWellFormed(string? pin) => pin is { Length: 6 } && pin.All(char.IsAsciiDigit);

    /// <param name="route">Por onde o celular chegou ao PC.</param>
    public PairingResult TryPair(string pin, string? deviceName, PhoneRoute? route = null)
    {
        PairingResult result;
        // Conferir, contar e bloquear sob a mesma trava impede driblar o limite com pedidos simultâneos.
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (Remaining(now) is var wait && wait > TimeSpan.Zero) return new PairingResult.Locked(wait);

            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(pin), Encoding.ASCII.GetBytes(store.Pin)))
            {
                _failures = 0;
                var (device, token) = devices.Register(deviceName, route);
                logger.LogInformation("Celular autorizado: {Nome}.", device.Name);
                result = new PairingResult.Paired(device, token);
            }
            else
            {
                _failures++;
                wait = PinLockoutPolicy.GetWait(_failures);
                _lockedUntil = now + wait;
                logger.LogWarning("PIN incorreto ({Erros} seguidos). Espera: {Espera}.", _failures, wait);
                result = wait > TimeSpan.Zero
                    ? new PairingResult.Locked(wait)
                    : new PairingResult.WrongPin(PinLockoutPolicy.FreeAttempts - _failures + 1);
            }
        }
        Changed?.Invoke();
        if (result is PairingResult.Paired paired) Paired?.Invoke(paired.Device);
        if (result is PairingResult.Locked locked) LockedOut?.Invoke(locked.Wait);
        return result;
    }

    /// <summary>Gera outro PIN e encerra o bloqueio. Celulares já autorizados continuam valendo.</summary>
    public void RenewPin()
    {
        lock (_gate)
        {
            store.RenewPin();
            _failures = 0;
            _lockedUntil = default;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Tira o acesso de um celular e troca o PIN. Quem entrou pelo QR code tem o antigo no histórico do navegador, e
    /// voltaria só de tocar nele.
    /// </summary>
    public void Remove(string deviceId)
    {
        devices.Revoke(deviceId);
        RenewPin();
    }

    private TimeSpan Remaining(DateTimeOffset now) => _lockedUntil > now ? _lockedUntil - now : TimeSpan.Zero;
}
