using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MeuDeck.Core.Security;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Certificates;

/// <summary>
/// Mantém a autoridade e o certificado do servidor. A autoridade é criada uma única vez, para o
/// celular não precisar reinstalar nada; o certificado do servidor é refeito quando o IP muda.
/// </summary>
public sealed class CertificateManager : IDisposable
{
    private const int MaxAddresses = 12;
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    private readonly string _folder;
    private readonly string _machineName;
    private readonly ISecretProtector _protector;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private X509Certificate2? _authority;
    private X509Certificate2? _server;

    public CertificateManager(
        string folder, string machineName, ISecretProtector protector, TimeProvider time,
        ILogger<CertificateManager> logger)
    {
        (_folder, _machineName, _protector, _time, _logger) = (folder, machineName, protector, time, logger);
    }

    /// <summary>Certificado em uso nas conexões HTTPS.</summary>
    public X509Certificate2 Server => _server ?? throw NotCreated();

    /// <summary>Parte pública da autoridade, para instalar no celular (formato DER).</summary>
    public byte[] AuthorityFile => _authority?.RawData ?? throw NotCreated();

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>
    /// Garante que o certificado valha para os endereços atuais do PC. Os endereços antigos são
    /// mantidos: alternar entre Wi-Fi e cabo não faz o Chrome repetir o aviso.
    /// </summary>
    /// <returns>Falso se o sistema não conseguiu criar ou abrir as chaves.</returns>
    public bool TryCover(IEnumerable<IPAddress> addresses)
    {
        lock (_gate)
        {
            try
            {
                Cover(addresses);
                return true;
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Não foi possível preparar o certificado.");
                return false;
            }
        }
    }

    private void Cover(IEnumerable<IPAddress> addresses)
    {
        if (_server is null) Open();

        var wanted = addresses.Where(LocalCertificateAuthority.CanCertify).ToList();
        var covered = AddressesOf(_server!);
        var expiring = _server!.NotAfter.ToUniversalTime() - Now.UtcDateTime < RenewBefore;
        if (!expiring && wanted.All(covered.Contains)) return;

        // O anterior não é descartado aqui: uma conexão pode estar no meio da troca de chaves com ele.
        _server = Issue([.. wanted.Concat(covered).Distinct().Take(MaxAddresses)]);
        _logger.LogInformation("Certificado refeito para: {Enderecos}.", string.Join(", ", AddressesOf(_server)));
    }

    private void Open()
    {
        Directory.CreateDirectory(_folder);
        var savedAuthority = Load("authority.bin");
        _authority = savedAuthority ?? Save("authority.bin", LocalCertificateAuthority.CreateAuthority(_machineName, Now));

        // Um certificado assinado por outra autoridade não serve mais.
        _server = (savedAuthority is null ? null : Load("server.bin")) ?? Issue([]);
    }

    public void Dispose()
    {
        _authority?.Dispose();
        _server?.Dispose();
    }

    private X509Certificate2 Issue(IReadOnlyCollection<IPAddress> addresses) =>
        Save("server.bin", LocalCertificateAuthority.IssueServerCertificate(
            _authority!, addresses.Append(IPAddress.Loopback).Distinct(), Now));

    private static List<IPAddress> AddressesOf(X509Certificate2 certificate) =>
        [.. certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(e => e.EnumerateIPAddresses())];

    private X509Certificate2 Save(string fileName, X509Certificate2 certificate)
    {
        using (certificate)
        {
            var pfx = certificate.Export(X509ContentType.Pkcs12);
            File.WriteAllBytes(Path.Combine(_folder, fileName), _protector.Protect(pfx));
            return OpenPfx(pfx);
        }
    }

    private X509Certificate2? Load(string fileName)
    {
        var path = Path.Combine(_folder, fileName);
        if (!File.Exists(path)) return null;
        try
        {
            var certificate = OpenPfx(_protector.Unprotect(File.ReadAllBytes(path)));
            if (certificate.NotAfter.ToUniversalTime() > Now.UtcDateTime) return certificate;
            certificate.Dispose();
        }
        catch (CryptographicException ex)
        {
            _logger.LogWarning(ex, "{Arquivo} não pôde ser aberto e será refeito.", fileName);
        }
        return null;
    }

    /// <summary>
    /// Reabrir o certificado a partir do PFX é necessário no Windows: o componente de TLS do sistema
    /// não aceita chaves que existem só na memória do processo.
    /// </summary>
    private static X509Certificate2 OpenPfx(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, password: null);

    private static InvalidOperationException NotCreated() => new("O certificado ainda não foi criado.");
}
