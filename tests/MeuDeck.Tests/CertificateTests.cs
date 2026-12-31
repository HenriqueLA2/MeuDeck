using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MeuDeck.Core.Certificates;
using MeuDeck.Core.Security;
using MeuDeck.Core.Server;

namespace MeuDeck.Tests;

public sealed class CertificateTests
{
    private static readonly IPAddress Wifi = IPAddress.Parse("192.168.0.10");
    private static readonly IPAddress Cable = IPAddress.Parse("192.168.0.77");

    /// <summary>
    /// Sem a autoridade instalada, o Chrome do celular aceita um certificado específico. Ligar um cabo ou uma VPN
    /// não pode trocar o de quem já está conectado pelo Wi-Fi.
    /// </summary>
    [Fact]
    public async Task Cada_endereco_tem_o_seu_certificado_e_um_novo_nao_mexe_nos_outros()
    {
        await using var test = new TestRuntime();
        var certificates = test.Runtime.Certificates;
        var wifi = certificates.For(Wifi);
        var cable = certificates.For(Cable);

        Assert.Equal([Wifi], AddressesOf(wifi));
        Assert.Equal([Cable], AddressesOf(cable));
        Assert.Equal(wifi.Thumbprint, certificates.For(Wifi).Thumbprint);
        Assert.Equal(wifi.Thumbprint, certificates.For(Wifi.MapToIPv6()).Thumbprint);
        Assert.True(test.ValidateWithMeuDeckAuthority(wifi));
        Assert.True(test.ValidateWithMeuDeckAuthority(cable));
    }

    [Fact]
    public async Task Certificados_nao_mudam_ao_reabrir_o_app()
    {
        await using var first = new TestRuntime();
        var (wifi, authority) = (first.Runtime.Certificates.For(Wifi).Thumbprint, first.Runtime.Certificates.AuthorityFile);
        await using var second = new TestRuntime(first.Folder);
        Assert.Equal(wifi, second.Runtime.Certificates.For(Wifi).Thumbprint);
        Assert.Equal(authority, second.Runtime.Certificates.AuthorityFile);
    }

    /// <summary>Quem vem da 1.0.0 já aceitou o aviso do Chrome para aquele certificado, que valia para vários endereços.</summary>
    [Fact]
    public async Task Certificado_da_versao_1_0_0_continua_valendo()
    {
        await using var first = new TestRuntime();
        var folder = Path.Combine(first.Folder, "certificates");
        var old = first.Runtime.Certificates.For(Wifi).Thumbprint;
        File.Move(Path.Combine(folder, $"server-{Wifi}.bin"), Path.Combine(folder, "server.bin"));

        await using var second = new TestRuntime(first.Folder);
        Assert.Equal(old, second.Runtime.Certificates.For(Wifi).Thumbprint);
        Assert.NotEqual(old, second.Runtime.Certificates.For(Cable).Thumbprint);
        Assert.Equal(old, second.Runtime.Certificates.For(Wifi).Thumbprint);
    }

    [Fact]
    public async Task Certificado_e_renovado_antes_de_vencer_com_o_app_aberto()
    {
        await using var test = new TestRuntime();
        var before = test.Runtime.Certificates.For(Wifi);
        test.Time.Advance(TimeSpan.FromDays(370));
        var after = test.Runtime.Certificates.For(Wifi);
        Assert.NotEqual(before.Thumbprint, after.Thumbprint);
        Assert.True(after.NotAfter > before.NotAfter);
        Assert.Equal(after.Thumbprint, test.Runtime.Certificates.For(Wifi).Thumbprint);
    }

    [Fact]
    public async Task No_fim_da_vida_da_autoridade_o_painel_continua_abrindo()
    {
        await using var test = new TestRuntime();
        test.Time.Advance(TimeSpan.FromDays(3640)); // ela vale por 10 anos
        var last = test.Runtime.Certificates.For(Wifi);
        Assert.True(test.ValidateWithMeuDeckAuthority(last));
        Assert.Equal(last.Thumbprint, test.Runtime.Certificates.For(Wifi).Thumbprint);
        await test.Runtime.Server.StartAsync(exposeToLan: false);
        Assert.Equal(ServerStatus.LocalOnly, test.Runtime.Server.Status);
    }

    /// <summary>Um PC com a bateria da placa gasta liga anos atrás e só acerta o relógio com a internet.</summary>
    [Fact]
    public async Task Relogio_atrasado_nao_troca_a_autoridade_nem_emite_certificado_vencido()
    {
        await using var first = new TestRuntime();
        var authority = first.Runtime.Certificates.AuthorityFile;
        var now = first.Time.GetUtcNow();

        await using var second = new TestRuntime(new TestSetup { Folder = first.Folder, Now = now.AddYears(-6) });
        Assert.Equal(authority, second.Runtime.Certificates.AuthorityFile);
        var issued = second.Runtime.Certificates.For(Cable);
        Assert.Equal([Cable], AddressesOf(issued));
        Assert.InRange(now, issued.NotBefore, issued.NotAfter);
    }

    [Fact]
    public async Task Arquivo_de_certificado_estragado_e_refeito()
    {
        await using var first = new TestRuntime();
        first.Runtime.Certificates.For(Wifi);
        File.WriteAllBytes(Path.Combine(first.Folder, "certificates", $"server-{Wifi}.bin"), [1, 2, 3]);
        await using var second = new TestRuntime(first.Folder);
        Assert.True(second.ValidateWithMeuDeckAuthority(second.Runtime.Certificates.For(Wifi)));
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
            authority, IPAddress.Parse(address), DateTimeOffset.UtcNow);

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
        await using var test = new TestRuntime(new TestSetup { Protector = new BrokenProtector() });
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

    private static List<IPAddress> AddressesOf(X509Certificate2 certificate) =>
        [.. certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single().EnumerateIPAddresses()];
}

/// <summary>Aceita o PIN, mas falha com qualquer coisa maior, como as chaves do certificado.</summary>
file sealed class BrokenProtector : ISecretProtector
{
    public byte[] Protect(byte[] data) => data.Length <= 6 ? data : throw new CryptographicException("chaves indisponíveis");

    public byte[] Unprotect(byte[] data) => data;
}
