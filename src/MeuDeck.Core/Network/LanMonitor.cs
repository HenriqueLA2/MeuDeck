using System.Net;
using System.Net.NetworkInformation;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Network;

/// <summary>Acompanha as redes do PC e responde quem pode falar com o servidor.</summary>
public sealed class LanMonitor : IDisposable
{
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);

    private readonly Func<IReadOnlyList<LanAddress>> _discover;
    private readonly NetworkPermissions _permissions;
    private readonly ILogger _logger;
    private readonly Timer _settle;
    private volatile IReadOnlyList<LanAddress> _addresses = [];

    public LanMonitor(
        Func<IReadOnlyList<LanAddress>> discover, NetworkPermissions permissions, ILogger<LanMonitor> logger)
    {
        (_discover, _permissions, _logger) = (discover, permissions, logger);
        _addresses = Discover();
        // Uma troca de rede gera vários avisos seguidos; espera assentar antes de reagir.
        _settle = new Timer(_ => RefreshSafely());
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
    }

    /// <summary>Endereços do PC em todas as redes locais, com o mais provável primeiro.</summary>
    public IReadOnlyList<LanAddress> Addresses => _addresses;

    /// <summary>Só os endereços em redes que a pessoa permitiu.</summary>
    public IReadOnlyList<LanAddress> AllowedAddresses =>
        [.. _addresses.Where(address => _permissions.IsAllowed(address.Network))];

    public event Action? Changed;

    /// <summary>
    /// Verdadeiro só para o próprio PC e para aparelhos na mesma sub-rede dele, em uma rede permitida.
    /// </summary>
    public bool CanConnect(IPAddress remote)
    {
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        return IPAddress.IsLoopback(remote) || AllowedAddresses.Any(address => address.Subnet.Contains(remote));
    }

    /// <summary>Relê as redes daqui a pouco, juntando avisos que chegam em sequência.</summary>
    public void RefreshSoon()
    {
        try
        {
            _settle.Change(SettleTime, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Um último aviso do sistema chegou enquanto o app fechava.
        }
    }

    /// <summary>Ninguém espera por esta releitura: uma exceção aqui derrubaria o app.</summary>
    private void RefreshSafely()
    {
        try
        {
            Refresh();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao reagir a uma mudança de rede.");
        }
    }

    public void Refresh()
    {
        var latest = Discover();
        if (latest.SequenceEqual(_addresses)) return;

        _addresses = latest;
        _logger.LogInformation("Redes do PC: {Redes}.", string.Join(", ", latest.Select(a =>
            $"{a.Address}/{a.PrefixLength} em {a.Network?.Name ?? "rede ainda não reconhecida"}")));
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

    private void OnNetworkChanged(object? sender, EventArgs e) => RefreshSoon();
}
