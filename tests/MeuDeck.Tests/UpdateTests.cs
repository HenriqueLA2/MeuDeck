using System.Net;
using MeuDeck.Core.Updates;

namespace MeuDeck.Tests;

public sealed class UpdateTests
{
    private const string Page = "https://github.com/HenriqueLA2/MeuDeck/releases";

    [Fact]
    public async Task Avisa_uma_vez_por_versao_mesmo_reabrindo()
    {
        var github = new FakeGitHub { Latest = $"{Page}/tag/v1.3.0" };
        await using var first = Open("1.2.0", github);
        List<string> news = [];
        first.Runtime.Updates!.Found += version => news.Add(version.Name);
        Assert.Null(first.Runtime.Updates.Available);

        await PassAsync(first, TimeSpan.FromMinutes(2));
        Assert.Equal($"{Page}/tag/v1.3.0", first.Runtime.Updates.Available?.Page);
        await PassAsync(first, TimeSpan.FromHours(25));
        Assert.Equal(["1.3.0"], news);

        // Reaberto, já sabe da versão sem perguntar, mas não repete o aviso.
        await using var second = Open("1.2.0", github, first.Folder);
        second.Runtime.Updates!.Found += version => news.Add(version.Name);
        Assert.Equal("1.3.0", second.Runtime.Updates.Available?.Name);
        github.Latest = $"{Page}/tag/v1.10.0";
        await PassAsync(second, TimeSpan.FromHours(50));
        Assert.Equal(["1.3.0", "1.10.0"], news);

        await using var updated = Open("1.10.0", github, first.Folder);
        Assert.Null(updated.Runtime.Updates!.Available);
    }

    [Fact]
    public async Task Pergunta_uma_vez_por_dia_e_tenta_de_novo_quando_falha()
    {
        var github = new FakeGitHub();
        await using var test = Open("1.2.0", github);
        await PassAsync(test, TimeSpan.FromMinutes(2)); // sem internet
        Assert.Single(github.Requests);
        github.Latest = $"{Page}/tag/v1.2.0";
        await PassAsync(test, TimeSpan.FromMinutes(40));
        Assert.Equal(2, github.Requests.Count);
        await PassAsync(test, TimeSpan.FromHours(20));
        Assert.Equal(2, github.Requests.Count);
        await PassAsync(test, TimeSpan.FromHours(5));
        Assert.Equal(3, github.Requests.Count);
        Assert.Null(test.Runtime.Updates!.Available);
    }

    /// <summary>O guia promete que o pedido não diz nada sobre a pessoa nem sobre o que ela usa.</summary>
    [Fact]
    public async Task O_pedido_e_o_de_um_visitante_qualquer()
    {
        var github = new FakeGitHub { Latest = $"{Page}/tag/v1.2.0" };
        await using var test = Open("1.2.0", github);
        await PassAsync(test, TimeSpan.FromMinutes(2));
        Assert.Equal([$"GET {Page}/latest | User-Agent: MeuDeck"], github.Requests);
    }

    [Fact]
    public async Task Desligado_nao_fala_com_a_internet_e_a_escolha_fica_guardada()
    {
        var github = new FakeGitHub { Latest = $"{Page}/tag/v9.0.0" };
        await using var first = Open("1.2.0", github);
        first.Runtime.Updates!.IsEnabled = false;
        await PassAsync(first, TimeSpan.FromDays(3));
        await using var second = Open("1.2.0", github, first.Folder);
        await PassAsync(second, TimeSpan.FromDays(3));
        Assert.False(second.Runtime.Updates!.IsEnabled);
        Assert.Empty(github.Requests);

        second.Runtime.Updates.IsEnabled = true;
        await UntilAsync(() => second.Runtime.Updates.Available is not null);
    }

    /// <summary>Um arquivo de opções não pode impedir o painel de abrir, nem trocar uma escolha que ninguém leu.</summary>
    [Fact]
    public async Task Opcoes_de_uma_versao_mais_nova_nao_impedem_de_abrir_e_o_app_nao_pergunta_nada()
    {
        var github = new FakeGitHub { Latest = $"{Page}/tag/v9.0.0" };
        await using var first = Open("1.2.0", github);
        var file = Path.Combine(first.Folder, "updates.json");
        const string content = """{ "version": 99, "channel": "beta" }""";
        File.WriteAllText(file, content);
        await using var second = Open("1.2.0", github, first.Folder);
        await PassAsync(second, TimeSpan.FromDays(3));
        Assert.Empty(github.Requests);
        Assert.Equal(content, File.ReadAllText(file));
    }

    [Theory]
    [InlineData("https://github.com/outra-pessoa/MeuDeck/releases/tag/v9.0.0")]
    [InlineData("https://github.com.example/HenriqueLA2/MeuDeck/releases/tag/v9.0.0")]
    [InlineData("https://github.com/HenriqueLA2/MeuDeck/releases/tag/v9.0.0?x=calc.exe")]
    [InlineData("https://github.com/HenriqueLA2/MeuDeck/releases")]
    [InlineData("/HenriqueLA2/MeuDeck/releases/tag/v9.0.0")]
    public async Task So_acredita_na_pagina_do_proprio_projeto(string location)
    {
        var github = new FakeGitHub { Latest = location };
        await using var test = Open("1.2.0", github);
        await PassAsync(test, TimeSpan.FromMinutes(2));
        Assert.Single(github.Requests);
        Assert.Null(test.Runtime.Updates!.Available);
    }

    private static TestRuntime Open(string version, FakeGitHub github, string? folder = null) =>
        new(new TestSetup { AppVersion = version, Web = github, Folder = folder });

    /// <summary>Adianta o relógio e espera as respostas, que chegam em outra linha de execução.</summary>
    private static async Task PassAsync(TestRuntime test, TimeSpan time)
    {
        test.Time.Advance(time);
        await Task.Delay(100);
    }

    private static async Task UntilAsync(Func<bool> check)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!check()) await Task.Delay(20, limit.Token);
    }

    /// <summary>Responde como a página "latest": manda para a da última versão. Sem uma, é como estar sem internet.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public string? Latest { get; set; }

        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.Select(header => $"{header.Key}: {string.Join(' ', header.Value)}");
            Requests.Add($"{request.Method} {request.RequestUri} | {string.Join(", ", headers)}");
            if (Latest is null) throw new HttpRequestException("sem internet");
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri(Latest, UriKind.RelativeOrAbsolute);
            return Task.FromResult(response);
        }

        protected override void Dispose(bool disposing)
        {
            // O mesmo GitHub de mentira atende mais de um MeuDeck.
        }
    }
}
