using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MeuDeck.Core.Certificates;

/// <summary>
/// Emite os certificados do painel. A autoridade criada aqui pode ser instalada no celular, então
/// ela nasce com uma restrição crítica (Name Constraints, RFC 5280): só serve para endereços de
/// rede local. Mesmo que a chave vazasse, não serviria para imitar um site da internet.
/// </summary>
internal static class LocalCertificateAuthority
{
    private const string LocalHostName = "localhost";
    private const string ServerAuthenticationOid = "1.3.6.1.5.5.7.3.1";
    private const string NameConstraintsOid = "2.5.29.30";
    /// <summary>O Android recusa certificados de servidor que valem por mais tempo.</summary>
    private static readonly TimeSpan ServerLifetime = TimeSpan.FromDays(398);

    private static readonly IPNetwork[] LocalNetworks =
    [
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("127.0.0.0/8"),
    ];

    public static bool CanCertify(IPAddress address) => LocalNetworks.Any(network => network.Contains(address));

    public static X509Certificate2 CreateAuthority(string machineName, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var name = new X500DistinguishedNameBuilder();
        name.AddOrganizationName("MeuDeck");
        name.AddCommonName($"MeuDeck ({machineName})");

        var request = new CertificateRequest(name.Build(), key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, critical: true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        request.CertificateExtensions.Add(CreateNameConstraints());

        return request.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));
    }

    public static X509Certificate2 IssueServerCertificate(X509Certificate2 authority, IPAddress address, DateTimeOffset now)
    {
        // Presa ao prazo da autoridade. Um relógio atrasado, como o de um PC com a bateria da placa gasta, daria um
        // certificado já vencido para o celular.
        var start = Later(now.AddDays(-1), authority.NotBefore);
        var end = Earlier(start + ServerLifetime, authority.NotAfter);

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=MeuDeck", key, HashAlgorithmName.SHA256);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(LocalHostName);
        names.AddIpAddress(address);

        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid(ServerAuthenticationOid)], critical: false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        request.CertificateExtensions.Add(
            X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, true, false));

        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        using var issued = request.Create(authority, start, end, serial);
        return issued.CopyWithPrivateKey(key);
    }

    private static DateTimeOffset Later(DateTimeOffset one, DateTimeOffset other) => one > other ? one : other;

    private static DateTimeOffset Earlier(DateTimeOffset one, DateTimeOffset other) => one < other ? one : other;

    /// <summary>
    /// O .NET não tem uma classe para esta extensão, então ela é montada em ASN.1. É preciso listar
    /// também um nome DNS: sem nenhum, a restrição valeria só para IPs e qualquer site passaria.
    /// </summary>
    private static X509Extension CreateNameConstraints()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            using (writer.PushSequence())
            {
                writer.WriteCharacterString(
                    UniversalTagNumber.IA5String, LocalHostName, new Asn1Tag(TagClass.ContextSpecific, 2));
            }
            foreach (var network in LocalNetworks)
            {
                var mask = uint.MaxValue << (32 - network.PrefixLength);
                byte[] addressAndMask =
                [
                    .. network.BaseAddress.GetAddressBytes(),
                    (byte)(mask >> 24), (byte)(mask >> 16), (byte)(mask >> 8), (byte)mask,
                ];
                using (writer.PushSequence())
                {
                    writer.WriteOctetString(addressAndMask, new Asn1Tag(TagClass.ContextSpecific, 7));
                }
            }
        }
        return new X509Extension(NameConstraintsOid, writer.Encode(), critical: true);
    }
}
