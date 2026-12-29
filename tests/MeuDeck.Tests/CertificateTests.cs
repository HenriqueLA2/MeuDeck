using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MeuDeck.Core.Certificates;
using MeuDeck.Core.Network;
using MeuDeck.Core.Security;
using MeuDeck.Core.Server;

namespace MeuDeck.Tests;

public sealed class CertificateTests
{
    [Fact]
    public async Task Certificado_acompanha_o_ip_sem_trocar_a_autoridade()
    {
        await using var test = new TestRuntime(null, Lan("192.168.0.10"));
        var certificates = test.Runtime.Certificates;
        var authority = certificates.AuthorityFile;
        var before = certificates.Server.Thumbprint;
        Assert.Contains(IPAddress.Parse("192.168.0.10"), AddressesOf(certificates.Server));

        test.Addresses = [Lan("192.168.0.77")];
        test.Runtime.Lan.Refresh();

        Assert.NotEqual(before, certificates.Server.Thumbprint);
        Assert.Contains(IPAddress.Parse("192.168.0.77"), AddressesOf(certificates.Server));
        Assert.Contains(IPAddress.Parse("192.168.0.10"), AddressesOf(certificates.Server));
        Assert.Equal(authority, certificates.AuthorityFile);
        Assert.True(test.ValidateWithMeuDeckAuthority(certificates.Server));
    }

    [Fact]
    public async Task Certificado_nao_muda_entre_reinicios_com_o_mesmo_ip()
    {
        await using var first = new TestRuntime(null, Lan("192.168.0.10"));
        await using var second = new TestRuntime(first.Folder, Lan("192.168.0.10"));
        Assert.Equal(first.Runtime.Certificates.Server.Thumbprint, second.Runtime.Certificates.Server.Thumbprint);
        Assert.Equal(first.Runtime.Certificates.AuthorityFile, second.Runtime.Certificates.AuthorityFile);
    }

    [Fact]
    public async Task Certificado_e_renovado_antes_de_vencer()
    {
        await using var test = new TestRuntime(null, Lan("192.168.0.10"));
        var before = test.Runtime.Certificates.Server.Thumbprint;
        test.Time.Advance(TimeSpan.FromDays(370));
        Assert.True(test.Runtime.Certificates.TryCover([IPAddress.Parse("192.168.0.10")]));
        Assert.NotEqual(before, test.Runtime.Certificates.Server.Thumbprint);
    }

    [Fact]
    public async Task Arquivo_de_certificado_estragado_e_refeito()
    {
        await using var first = new TestRuntime(null, Lan("192.168.0.10"));
        File.WriteAllBytes(Path.Combine(first.Folder, "certificates", "server.bin"), [1, 2, 3]);
        await using var second = new TestRuntime(first.Folder, Lan("192.168.0.10"));
        Assert.True(second.ValidateWithMeuDeckAuthority(second.Runtime.Certificates.Server));
    }

    [Theory]
    [InlineData("192.168.7.7", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    public void Autoridade_so_consegue_certificar_enderecos_de_rede_local(string address, bool valid)
    {
        using var authority = LocalCertificateAuthority.CreateAuthority("PC", DateTimeOffset.UtcNow);
        using var certificate = LocalCertificateAuthority.IssueServerCertificate(
            authority, [IPAddress.Parse(address)], DateTimeOffset.UtcNow);

        Assert.Equal(valid, BuildsTrustedChain(authority, certificate));
        Assert.Equal(valid, LocalCertificateAuthority.CanCertify(IPAddress.Parse(address)));
    }

    [Fact]
    public void Autoridade_nao_consegue_imitar_um_site()
    {
        using var authority = LocalCertificateAuthority.CreateAuthority("PC", DateTimeOffset.UtcNow);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=banco.example", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("banco.example");
        request.CertificateExtensions.Add(names.Build());
        using var forged = request.Create(authority, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1), [1, 2, 3]);

        Assert.False(BuildsTrustedChain(authority, forged));
    }

    [Fact]
    public async Task Falha_nas_chaves_do_sistema_vira_explicacao_em_vez_de_derrubar_o_app()
    {
        await using var test = new TestRuntime(protector: new BrokenProtector());
        await test.Runtime.Server.StartAsync(exposeToLan: false);
        Assert.Equal(ServerStatus.Failed, test.Runtime.Server.Status);
        Assert.Contains("certificado", test.Runtime.Server.Problem);
    }

    private static bool BuildsTrustedChain(X509Certificate2 authority, X509Certificate2 certificate)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(authority);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    }

    private static LanAddress Lan(string address) => new(IPAddress.Parse(address), 24, "Wi-Fi", true, TestRuntime.Home);

    private static List<IPAddress> AddressesOf(X509Certificate2 certificate) =>
        [.. certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single().EnumerateIPAddresses()];
}

/// <summary>Aceita o PIN, mas falha com qualquer coisa maior, como as chaves do certificado.</summary>
file sealed class BrokenProtector : ISecretProtector
{
    public byte[] Protect(byte[] data) => data.Length <= 6 ? data : throw new CryptographicException("chaves indisponíveis");

    public byte[] Unprotect(byte[] data) => data;
}
