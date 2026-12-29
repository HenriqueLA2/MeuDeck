using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Network;

/// <summary>Acompanha os endereços do PC e responde se alguém está na mesma rede local.</summary>
public sealed class LanMonitor : IDisposable
{
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);

    private readonly Func<IReadOnlyList<LanAddress>> _discover;
    private readonly ILogger _logger;
    private readonly Timer _settle;
    private volatile IReadOnlyList<LanAddress> _addresses = [];

    public LanMonitor(Func<IReadOnlyList<LanAddress>> discover, ILogger<LanMonitor> logger)
    {
        (_discover, _logger) = (discover, logger);
        _addresses = Discover();
        // Uma troca de rede gera vários avisos seguidos; espera assentar antes de reagir.
        _settle = new Timer(_ => Refresh());
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
    }

    /// <summary>Endereços do PC, com o mais provável primeiro.</summary>
    public IReadOnlyList<LanAddress> Addresses => _addresses;

    public event Action? Changed;

    /// <summary>Verdadeiro só para o próprio PC e para aparelhos na mesma sub-rede.</summary>
    public bool IsLocal(IPAddress remote)
    {
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        return IPAddress.IsLoopback(remote) || _addresses.Any(address => address.Subnet.Contains(remote));
    }

    public void Refresh()
    {
        var latest = Discover();
        if (latest.SequenceEqual(_addresses)) return;

        _addresses = latest;
        _logger.LogInformation("Endereços do PC: {Enderecos}.", string.Join(", ", latest.Select(a => $"{a.Address}/{a.PrefixLength}")));
        Changed?.Invoke();
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _settle.Dispose();
    }

    /// <summary>O sistema pode falhar ao listar as placas de rede, por exemplo durante uma troca.</summary>
    private IReadOnlyList<LanAddress> Discover()
    {
        try
        {
            return _discover();
        }
        catch (NetworkInformationException ex)
        {
            _logger.LogError(ex, "Não foi possível listar as redes do PC.");
            return _addresses;
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => _settle.Change(SettleTime, Timeout.InfiniteTimeSpan);
}
