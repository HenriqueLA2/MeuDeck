using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Certificates;

/// <summary>
/// Guarda a autoridade deste PC e um certificado para cada endereço dele.
/// <para>
/// Sem a autoridade instalada, o Chrome do celular confia em um certificado específico, e em nenhum outro. Se um só
/// valesse para todos os endereços, ligar um cabo ou uma VPN trocaria o certificado e derrubaria quem está no Wi-Fi.
/// Com um para cada, o do Wi-Fi continua o mesmo.
/// </para>
/// </summary>
public sealed class CertificateManager : IDisposable
{
    private const string AuthorityName = "authority";
    /// <summary>Até a versão 1.0.0, este era o único e valia para vários endereços. Continua em uso até vencer.</summary>
    private const string ServerName = "server";
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    private readonly string _folder;
    private readonly string _machineName;
    private readonly ISecretProtector _protector;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly List<Issued> _servers = [];
    private X509Certificate2? _authority;

    public CertificateManager(
        string folder, string machineName, ISecretProtector protector, TimeProvider time, ILogger<CertificateManager> logger)
    {
        (_folder, _machineName, _protector, _time, _logger) = (folder, machineName, protector, time, logger);
    }

    /// <summary>Parte pública da autoridade, para instalar no celular (formato DER).</summary>
    public byte[] AuthorityFile => _authority?.RawData ?? throw NotCreated();

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>Abre ou cria a autoridade e o certificado do próprio PC.</summary>
    /// <returns>Falso se o sistema não conseguiu criar ou abrir as chaves.</returns>
    public bool TryPrepare()
    {
        lock (_gate)
        {
            try
            {
                if (_authority is null) Open();
                Find(IPAddress.Loopback, issue: true);
                return true;
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                _logger.LogError(ex, "Não foi possível preparar o certificado.");
                _authority = null; // a próxima tentativa recomeça do zero
                return false;
            }
        }
    }

    /// <summary>
    /// Certificado para quem conectou por este endereço do PC. É criado na primeira conexão e renovado quando
    /// está para vencer, sem precisar reiniciar o servidor.
    /// </summary>
    public X509Certificate2 For(IPAddress? address)
    {
        if (address is { IsIPv4MappedToIPv6: true }) address = address.MapToIPv4();
        lock (_gate)
        {
            if (address is not null && LocalCertificateAuthority.CanCertify(address))
            {
                try
                {
                    return Find(address, issue: true)!;
                }
                catch (Exception ex) when (IsExpected(ex))
                {
                    _logger.LogError(ex, "Não foi possível criar o certificado de {Endereco}.", address);
                }
            }
            return Find(address, issue: false) ?? _servers.FirstOrDefault()?.Certificate ?? throw NotCreated();
        }
    }

    public void Dispose()
    {
        _authority?.Dispose();
        foreach (var server in _servers) server.Certificate.Dispose();
    }

    /// <param name="issue">Cria um se não houver, ou se o que há está para vencer.</param>
    private X509Certificate2? Find(IPAddress? address, bool issue)
    {
        var known = _servers.Where(server => address is not null && server.Addresses.Contains(address))
            .MaxBy(server => server.Certificate.NotAfter)?.Certificate;
        if (!issue || (known is not null && !NeedsRenewal(known))) return known;

        // O anterior não é descartado: uma conexão pode estar no meio da troca de chaves com ele.
        var certificate = Save(
            $"{ServerName}-{address}", LocalCertificateAuthority.IssueServerCertificate(_authority ?? throw NotCreated(), address!, Now));
        _servers.Add(new Issued(certificate));
        _logger.LogInformation("Certificado criado para {Endereco}.", address);
        return certificate;
    }

    /// <summary>No último mês da própria autoridade, um certificado novo não duraria mais que o atual.</summary>
    private bool NeedsRenewal(X509Certificate2 server) =>
        server.NotAfter - Now < RenewBefore && server.NotAfter < _authority!.NotAfter;

    private void Open()
    {
        Directory.CreateDirectory(_folder);
        var saved = Load(AuthorityName);
        _authority = saved ?? Save(AuthorityName, LocalCertificateAuthority.CreateAuthority(_machineName, Now));
        _servers.Clear();
        foreach (var name in Directory.GetFiles(_folder, $"{ServerName}*.bin").Order().Select(file => Path.GetFileNameWithoutExtension(file)))
        {
            // Um certificado assinado por outra autoridade não serve mais.
            if (saved is not null && Load(name) is { } server) _servers.Add(new Issued(server));
            else TryDelete(name);
        }
    }

    /// <summary>Sem espaço no disco, o certificado vale até o app fechar. Melhor que não deixar ninguém conectar.</summary>
    private X509Certificate2 Save(string name, X509Certificate2 certificate)
    {
        using (certificate)
        {
            var pfx = certificate.Export(X509ContentType.Pkcs12);
            var secret = _protector.Protect(pfx);
            try
            {
                File.WriteAllBytes(PathOf(name), secret);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "O certificado {Nome} não pôde ser guardado.", name);
                TryDelete(name); // um arquivo pela metade só atrapalharia na próxima vez
            }
            return OpenPfx(pfx);
        }
    }

    private void TryDelete(string name)
    {
        try
        {
            File.Delete(PathOf(name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "O certificado {Nome} não pôde ser apagado.", name);
        }
    }

    /// <returns>Nulo se o arquivo não existe, não abre neste PC ou já venceu.</returns>
    private X509Certificate2? Load(string name)
    {
        if (!File.Exists(PathOf(name))) return null;
        try
        {
            var certificate = OpenPfx(_protector.Unprotect(File.ReadAllBytes(PathOf(name))));
            // Só o fim conta. Um começo no futuro quer dizer que o relógio do PC está atrasado agora.
            if (certificate.NotAfter > Now) return certificate;
            certificate.Dispose();
        }
        catch (CryptographicException ex)
        {
            _logger.LogWarning(ex, "O certificado {Nome} não pôde ser aberto e será refeito.", name);
        }
        return null;
    }

    private string PathOf(string name) => Path.Combine(_folder, $"{name}.bin");

    /// <summary>
    /// Reabrir o certificado a partir do PFX é necessário no Windows: o componente de TLS do sistema
    /// não aceita chaves que existem só na memória do processo.
    /// </summary>
    private static X509Certificate2 OpenPfx(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, password: null);

    /// <summary>A última é como o .NET recusa emitir um certificado depois que a própria autoridade venceu.</summary>
    private static bool IsExpected(Exception ex) =>
        ex is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException;

    private static InvalidOperationException NotCreated() => new("O certificado ainda não foi criado.");

    /// <summary>Um certificado e os endereços para que ele vale, lidos uma vez só.</summary>
    private sealed record Issued(X509Certificate2 Certificate)
    {
        public IReadOnlySet<IPAddress> Addresses { get; } = Certificate.Extensions
            .OfType<X509SubjectAlternativeNameExtension>().SelectMany(extension => extension.EnumerateIPAddresses()).ToHashSet();
    }
}
