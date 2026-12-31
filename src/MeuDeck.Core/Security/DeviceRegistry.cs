using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using MeuDeck.Core.Network;

namespace MeuDeck.Core.Security;

/// <summary>Emite, confere e revoga a chave própria de cada celular.</summary>
/// <param name="isConnected">Diz se um celular está com o painel aberto agora.</param>
public sealed class DeviceRegistry(SecurityStore store, PhoneRoutes routes, TimeProvider time, Func<string, bool> isConnected)
{
    private const int MaxDevices = 20;
    private const int MaxNameLength = 60;

    /// <summary>Perdidos na conferência anterior: um endereço pode sumir só por uns segundos, enquanto a rede volta.</summary>
    private HashSet<string> _suspects = [];

    public IReadOnlyList<PairedDevice> Devices => store.Devices;

    public event Action? Changed;

    /// <summary>Avisa quando um celular perde o acesso, para derrubar conexões abertas.</summary>
    public event Action<string>? Revoked;

    /// <summary>Cadastra um celular e devolve a chave. É a única vez em que ela existe em texto.</summary>
    public (PairedDevice Device, string Token) Register(string? name, PhoneRoute? route = null)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow();
        var device = new PairedDevice(
            Guid.NewGuid().ToString("N"), CleanText.OneLine(name, MaxNameLength) ?? "Celular", Hash(token), now, now, route);

        List<PairedDevice> dropped = [];
        store.SetDevices(devices =>
        {
            // Quem lê o QR code de novo porque o PC mudou de endereço toma o lugar do cadastro que ficou sem uso.
            var replaced = devices.FirstOrDefault(known => routes.IsLost(known) && ModelOf(known) == ModelOf(device));
            List<PairedDevice> kept =
            [
                .. devices.Where(known => known != replaced)
                    .OrderByDescending(known => isConnected(known.Id)).ThenByDescending(known => known.LastSeenAt)
                    .Take(MaxDevices - 1),
            ];
            dropped = [.. devices.Except(kept)];
            return [.. kept, device];
        });
        foreach (var old in dropped) Revoked?.Invoke(old.Id);
        Changed?.Invoke();
        return (device, token);
    }

    public PairedDevice? Authenticate(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;

        var presented = Encoding.ASCII.GetBytes(Hash(token));
        return store.Devices.FirstOrDefault(device =>
            CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(device.TokenHash), presented));
    }

    /// <param name="route">Por onde ele chegou. Nula, mantém a que já se conhecia.</param>
    public void MarkSeen(string id, PhoneRoute? route)
    {
        var now = time.GetUtcNow();
        Change(id, device => device with { LastSeenAt = now, Route = route ?? device.Route });
        Changed?.Invoke();
    }

    public void Revoke(string id)
    {
        store.SetDevices(devices => [.. devices.Where(device => device.Id != id)]);
        Revoked?.Invoke(id);
        Changed?.Invoke();
    }

    /// <summary>
    /// Celulares que ficaram com um endereço antigo do PC. Cada um sai aqui uma única vez, e só depois de
    /// continuar perdido em duas conferências seguidas.
    /// </summary>
    public IReadOnlyList<PairedDevice> TakeLost()
    {
        var lost = Devices.Where(device => device.Route is { IsWarned: false } && routes.IsLost(device)).ToList();
        var confirmed = lost.Where(device => _suspects.Contains(device.Id)).ToList();
        _suspects = [.. lost.Except(confirmed).Select(device => device.Id)];
        foreach (var device in confirmed) Change(device.Id, known => known with { Route = known.Route! with { IsWarned = true } });
        return confirmed;
    }

    private void Change(string id, Func<PairedDevice, PairedDevice> change) =>
        store.SetDevices(devices => [.. devices.Select(device => device.Id == id ? change(device) : device)]);

    /// <summary>"SM-S911B, Android 15" e "SM-S911B, Android 16" são o mesmo aparelho, antes e depois de uma atualização.</summary>
    private static string ModelOf(PairedDevice device) => device.Name.Split(',')[0];

    private static string Hash(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
