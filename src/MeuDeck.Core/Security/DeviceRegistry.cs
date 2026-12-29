using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MeuDeck.Core.Security;

/// <summary>Emite, confere e revoga a chave própria de cada celular.</summary>
public sealed class DeviceRegistry(SecurityStore store, TimeProvider time)
{
    private const int MaxDevices = 20;
    private const int MaxNameLength = 60;

    public IReadOnlyList<PairedDevice> Devices => store.Devices;

    public event Action? Changed;

    /// <summary>Avisa quando um celular perde o acesso, para derrubar conexões abertas.</summary>
    public event Action<string>? Revoked;

    /// <summary>Cadastra um celular e devolve a chave. É a única vez em que ela existe em texto.</summary>
    public (PairedDevice Device, string Token) Register(string? name)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow();
        var device = new PairedDevice(Guid.NewGuid().ToString("N"), CleanName(name), Hash(token), now, now);

        store.SetDevices(devices =>
            [.. devices.OrderByDescending(d => d.LastSeenAt).Take(MaxDevices - 1), device]);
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

    public void MarkSeen(string id)
    {
        var now = time.GetUtcNow();
        store.SetDevices(devices =>
            [.. devices.Select(device => device.Id == id ? device with { LastSeenAt = now } : device)]);
        Changed?.Invoke();
    }

    public void Revoke(string id)
    {
        store.SetDevices(devices => [.. devices.Where(device => device.Id != id)]);
        Revoked?.Invoke(id);
        Changed?.Invoke();
    }

    private static string Hash(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>O nome vem do celular: remove caracteres de controle e limita o tamanho.</summary>
    private static string CleanName(string? name)
    {
        var clean = new string([.. (name ?? "").Where(c => !char.IsControl(c)).Take(MaxNameLength)]).Trim();
        return clean.Length > 0 ? clean : "Celular";
    }
}
