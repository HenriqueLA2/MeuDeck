using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MeuDeck.Core.Apps;
using MeuDeck.Core.Images;
using MeuDeck.Core.Server;

namespace MeuDeck.Tests;

/// <summary>Conversa com o servidor HTTPS de verdade, do jeito que um navegador faria.</summary>
public sealed class ServerTests : IAsyncLifetime
{
    private readonly TestRuntime _test = new();
    private readonly CookieContainer _cookies = new();

    public async ValueTask InitializeAsync() => await _test.Runtime.Server.StartAsync(exposeToLan: false);

    public ValueTask DisposeAsync() => _test.DisposeAsync();

    [Fact]
    public async Task Sem_pin_o_websocket_e_recusado()
    {
        using var socket = CreateSocket(_test.Origin);
        await Assert.ThrowsAsync<WebSocketException>(() => ConnectAsync(socket));
        Assert.Equal(HttpStatusCode.Unauthorized, socket.HttpStatusCode);
    }

    [Theory]
    [InlineData("/ws")]
    [InlineData("/ws/")]
    [InlineData("/WS")]
    public async Task Outra_pagina_nao_consegue_abrir_o_websocket(string path)
    {
        await PairAsync();
        using var socket = CreateSocket("https://site-malicioso.example");
        await Assert.ThrowsAsync<WebSocketException>(() => ConnectAsync(socket, path));
        Assert.Equal(HttpStatusCode.Forbidden, socket.HttpStatusCode);
    }

    [Fact]
    public async Task Outra_pagina_nao_consegue_tentar_o_pin()
    {
        using var browser = _test.CreateBrowser();
        browser.DefaultRequestHeaders.Remove("Origin");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendPinAsync(browser)).StatusCode);
        browser.DefaultRequestHeaders.Add("Origin", "https://site-malicioso.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendPinAsync(browser)).StatusCode);
        Assert.Empty(_test.Runtime.Devices.Devices);
    }

    [Fact]
    public async Task Nome_de_host_desconhecido_e_recusado()
    {
        using var browser = _test.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/session") { Headers = { Host = "site-malicioso.example" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Pin_certo_entrega_cookie_protegido()
    {
        using var browser = _test.CreateBrowser(_cookies);
        var response = await SendPinAsync(browser);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.StartsWith("__host-meudeck=", cookie);
        Assert.All(new[] { "secure", "httponly", "samesite=strict", "path=/" }, part => Assert.Contains(part, cookie));
        Assert.True((await SessionAsync(browser)).GetProperty("paired").GetBoolean());
        // Uma conexão antiga não pode continuar respondendo depois que o Chrome passa a recusar as novas.
        Assert.True((await browser.GetAsync("/api/session")).Headers.ConnectionClose);
    }

    [Theory]
    [InlineData("""{"pin":"12345"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"pin":"abcdef"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"pin":"１２３４５６"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{}""", HttpStatusCode.BadRequest)]
    [InlineData("""isto não é json""", HttpStatusCode.BadRequest)]
    public async Task Pedido_malformado_nao_conta_como_tentativa(string body, HttpStatusCode expected)
    {
        using var browser = _test.CreateBrowser();
        for (var i = 0; i < 6; i++)
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            Assert.Equal(expected, (await browser.PostAsync("/api/pair", content)).StatusCode);
        }
        Assert.Equal(TimeSpan.Zero, _test.Runtime.Pairing.LockedFor);
    }

    [Fact]
    public async Task Bloqueio_informa_quanto_esperar()
    {
        using var browser = _test.CreateBrowser();
        var wrong = _test.Runtime.Pairing.Pin == "000000" ? "000001" : "000000";
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await SendPinAsync(browser, wrong)).StatusCode);

        var locked = await SendPinAsync(browser, wrong);
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Equal(30, (await ReadJsonAsync(locked)).GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendPinAsync(browser)).StatusCode);
    }

    [Fact]
    public async Task Toque_executa_a_acao_cadastrada_e_nada_mais()
    {
        await PairAsync();
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        Assert.Equal("PC-TESTE", (await ReceiveAsync(socket, "hello")).GetProperty("pc").GetString());
        var buttons = (await ReceiveAsync(socket, "layout")).GetProperty("pages")[0].GetProperty("buttons").EnumerateArray().ToList();
        Assert.All(buttons, button => Assert.False(button.TryGetProperty("action", out _)));
        Assert.Contains(buttons, button => button.GetProperty("id").GetString() == "test-connection");

        await SendAsync(socket, new { type = "press", button = "test-connection", seq = 7 });
        var ok = await ReceiveAsync(socket, "result");
        Assert.True(ok.GetProperty("ok").GetBoolean());
        Assert.Equal(7, ok.GetProperty("seq").GetInt32());
        Assert.Single(_test.Notifier.Messages);

        await SendAsync(socket, new { type = "press", button = "calc.exe", seq = 8, action = new { type = "test" }, command = "calc.exe" });
        Assert.False((await ReceiveAsync(socket, "result")).GetProperty("ok").GetBoolean());
        Assert.Single(_test.Notifier.Messages);
    }

    [Fact]
    public async Task Mensagens_invalidas_nao_derrubam_a_conexao()
    {
        await PairAsync();
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        foreach (var text in new[]
        {
            "lixo", "[]", "null", "{}", """{"type":"apagar-tudo"}""", """{"type":"press"}""", """{"type":"edit","seq":1}""",
            """{"type":"edit","seq":1,"edit":{}}""", """{"type":"edit","seq":1,"edit":{"kind":"formatar"}}""",
            """{"type":"edit","seq":1,"edit":{"kind":"deleteButton"}}""", """{"type":"edit","seq":1,"edit":{"kind":"deleteButton","id":null}}""",
            """{"type":"edit","seq":1,"edit":{"kind":"moveButtons","ids":[null],"page":"main"}}""",
        })
            await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, default);

        await SendAsync(socket, new { type = "ping", seq = 42 });
        Assert.Equal(42, (await ReceiveAsync(socket, "pong")).GetProperty("seq").GetInt32());
    }

    [Fact]
    public async Task Mensagem_gigante_encerra_a_conexao()
    {
        await PairAsync();
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        await socket.SendAsync(new byte[20_000], WebSocketMessageType.Text, true, default);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, await WaitForCloseAsync(socket));
    }

    [Fact]
    public async Task Remover_o_celular_no_pc_derruba_a_conexao_na_hora()
    {
        await PairAsync();
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        await ReceiveAsync(socket, "layout");
        Assert.Single(_test.Runtime.Hub.Phones);

        _test.Runtime.Devices.Revoke(_test.Runtime.Devices.Devices[0].Id);

        Assert.Equal((WebSocketCloseStatus)DeckHub.AccessRevoked, await WaitForCloseAsync(socket));
        using var again = CreateSocket(_test.Origin);
        await Assert.ThrowsAsync<WebSocketException>(() => ConnectAsync(again));
        Assert.Equal(HttpStatusCode.Unauthorized, again.HttpStatusCode);
    }

    /// <summary>A tela de desconectar promete que, para voltar, será preciso digitar o PIN.</summary>
    [Fact]
    public async Task Celular_que_se_desconecta_nao_volta_pelo_historico()
    {
        await PairAsync();
        var old = _test.Runtime.Pairing.Pin;
        using var phone = _test.CreateBrowser(_cookies);
        (await phone.PostAsync("/api/unpair", null)).EnsureSuccessStatusCode();
        Assert.Empty(_test.Runtime.Devices.Devices);
        Assert.False((await SendPinAsync(phone, old)).IsSuccessStatusCode);
        Assert.True((await SendPinAsync(phone)).IsSuccessStatusCode);
    }

    /// <summary>Um aparelho modificado pode ignorar a despedida e segurar a conexão, mas não é mais obedecido.</summary>
    [Fact]
    public async Task Celular_removido_que_segura_a_conexao_nao_e_mais_obedecido()
    {
        await PairAsync();
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        await SendAsync(socket, new { type = "press", button = "test-connection", seq = 1 });
        await ReceiveAsync(socket, "result");
        Assert.Single(_test.Notifier.Messages);

        _test.Runtime.Devices.Revoke(_test.Runtime.Devices.Devices[0].Id);
        var before = _test.Runtime.Config.Current;
        for (var i = 0; i < 10; i++)
        {
            await SendAsync(socket, new { type = "press", button = "test-connection", seq = 10 + i });
            await SendAsync(socket, new { type = "edit", seq = 30 + i, edit = new { kind = "createPage", name = "Invasão" } });
        }
        // Sem responder ao fechamento, a conexão é cortada à força pouco depois.
        await UntilAsync(() => _test.Runtime.Hub.Phones.Count == 0);
        Assert.Single(_test.Notifier.Messages);
        Assert.Same(before, _test.Runtime.Config.Current);
    }

    [Fact]
    public async Task Com_o_disco_cheio_o_celular_conecta_e_nao_deixa_fantasmas()
    {
        await PairAsync();
        var obstacle = Directory.CreateDirectory(Path.Combine(_test.Folder, "security.json.tmp"));
        using (var socket = CreateSocket(_test.Origin))
        {
            await ConnectAsync(socket);
            await ReceiveAsync(socket, "layout");
            Assert.Single(_test.Runtime.Hub.Phones);
        }
        await UntilAsync(() => _test.Runtime.Hub.Phones.Count == 0);
        obstacle.Delete();
    }

    /// <summary>Uma lâmpada invadida no mesmo Wi-Fi não pode impedir o celular do dono de conectar.</summary>
    [Fact]
    public async Task Um_aparelho_so_nao_ocupa_todas_as_conexoes()
    {
        var port = _test.Runtime.Server.Port;
        List<TcpClient> silent = [];
        var refused = 0;
        try
        {
            for (var i = 0; i < 120; i++)
            {
                var client = new TcpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
                silent.Add(client);
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, port, Timeout());
                }
                catch (SocketException)
                {
                    refused++; // cortada tão depressa que nem terminou de conectar
                }
            }
            Assert.InRange(refused, 0, 100);
            using var browser = _test.CreateBrowser();
            Assert.False((await SessionAsync(browser)).GetProperty("paired").GetBoolean());
        }
        finally
        {
            silent.ForEach(client => client.Dispose());
        }
    }

    [Fact]
    public async Task Fechar_o_app_avisa_o_celular_e_reabrir_mantem_o_acesso()
    {
        await PairAsync();
        var port = _test.Runtime.Server.Port;
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        var closing = WaitForCloseAsync(socket);
        await _test.Runtime.Server.StopAsync();
        Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, await closing);

        await _test.Runtime.Server.StartAsync(exposeToLan: false);
        Assert.Equal(port, _test.Runtime.Server.Port);
        using var again = CreateSocket(_test.Origin);
        await ConnectAsync(again);
        await ReceiveAsync(again, "layout");
    }

    [Fact]
    public async Task Porta_ocupada_passa_para_a_seguinte()
    {
        await using var second = new TestRuntime();
        await second.Runtime.Server.StartAsync(exposeToLan: false);
        Assert.NotEqual(_test.Runtime.Server.Port, second.Runtime.Server.Port);
        Assert.Equal(ServerStatus.LocalOnly, second.Runtime.Server.Status);
    }

    /// <summary>A porta está no link do celular: trocá-la à toa obrigaria a ler o QR code de novo.</summary>
    [Fact]
    public async Task Porta_ocupada_por_instantes_continua_a_mesma()
    {
        var port = _test.Runtime.Server.Port;
        await _test.Runtime.Server.StopAsync();
        var other = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        other.Start();
        await using var patient = new TestRuntime(new TestSetup { Folder = _test.Folder, PortPatience = TimeSpan.FromSeconds(8) });
        var starting = patient.Runtime.Server.StartAsync(exposeToLan: false);
        await Task.Delay(700);
        Assert.False(starting.IsCompleted);
        other.Stop();
        await starting;
        Assert.Equal(port, patient.Runtime.Server.Port);
    }

    [Fact]
    public async Task Endereco_digitado_sem_https_e_redirecionado()
    {
        var port = _test.Runtime.Server.Port;
        var redirect = await SendPlainHttpAsync($"127.0.0.1:{port}");
        Assert.StartsWith("HTTP/1.1 307", redirect);
        Assert.Contains($"Location: https://127.0.0.1:{port}/\r\n", redirect);
        foreach (var host in new[] { "site-malicioso.example", $"site-malicioso.example:{port}", $"127.0.0.1:{port}\nX-Extra: 1", "127.0.0.1:+80", "" })
            Assert.StartsWith("HTTP/1.1 400", await SendPlainHttpAsync(host));
    }

    [Fact]
    public async Task Painel_e_entregue_com_protecoes_e_sem_repetir_o_que_nao_mudou()
    {
        using var browser = _test.CreateBrowser();
        var page = await browser.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("default-src 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.DoesNotContain("{{", await page.Content.ReadAsStringAsync());

        using var request = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { IfNoneMatch = { page.Headers.ETag! } } };
        Assert.Equal(HttpStatusCode.NotModified, (await browser.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/../security.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/panel.json")).StatusCode);
    }

    [Fact]
    public async Task Celular_recebe_a_musica_ao_conectar_e_a_cada_mudanca()
    {
        await PairAsync();
        _test.Media.Play("Primeira", "Alguém", FakeMedia.Cover(1));
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);

        var live = await ReceiveAsync(socket, "live");
        Assert.Equal("Primeira", live.GetProperty("nowPlaying").GetProperty("title").GetString());
        var key = live.GetProperty("buttons").GetProperty("spotify-play-pause");
        Assert.Equal(("Primeira", "pause"), (key.GetProperty("name").GetString(), key.GetProperty("icon").GetString()));

        _test.Media.Change(_test.Media.State with { IsPlaying = false });
        key = (await ReceiveAsync(socket, "live")).GetProperty("buttons").GetProperty("spotify-play-pause");
        Assert.Equal("play", key.GetProperty("icon").GetString());

        _test.Media.Change(MeuDeck.Core.Media.MediaState.Closed);
        live = await ReceiveAsync(socket, "live");
        Assert.False(live.TryGetProperty("nowPlaying", out _));
        Assert.False(live.GetProperty("buttons").GetProperty("spotify-next").GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task Capa_exige_a_chave_e_sai_do_endereco_informado()
    {
        _test.Media.Play("Música", cover: FakeMedia.Cover(1));
        var path = FakeMedia.Cover(1).Path;
        using var stranger = _test.CreateBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(path)).StatusCode);

        await PairAsync();
        using var phone = _test.CreateBrowser(_cookies);
        var cover = await phone.GetAsync(path);
        Assert.Equal("image/png", cover.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FakeMedia.Cover(1).Content, await cover.Content.ReadAsByteArrayAsync());

        _test.Media.Play("Outra", cover: FakeMedia.Cover(2));
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Foto_do_tema_vai_ao_pc_e_volta_para_todos_os_celulares()
    {
        await PairAsync();
        using var phone = _test.CreateBrowser(_cookies);
        var id = await SendPhotoAsync(phone, Photo);
        using var other = CreateSocket(_test.Origin);
        await ConnectAsync(other);
        await ReceiveAsync(other, "layout");
        await SendAsync(other, new { type = "edit", seq = 1, edit = new { kind = "setCustomTheme", color = "#102030", shape = "round", photo = id } });

        var layout = await ReceiveAsync(other, "layout");
        Assert.Equal("custom", layout.GetProperty("theme").GetString());
        var custom = layout.GetProperty("customTheme");
        Assert.Equal(("#102030", "round", id), (custom.GetProperty("color").GetString(), custom.GetProperty("shape").GetString(), custom.GetProperty("photo").GetString()));
        var image = await phone.GetAsync($"/api/images/{id}");
        Assert.Equal("image/webp", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Photo, await image.Content.ReadAsByteArrayAsync());
        using var stranger = _test.CreateBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync($"/api/images/{id}")).StatusCode);
    }

    [Fact]
    public async Task So_um_celular_autorizado_manda_foto_e_so_uma_imagem_de_tamanho_razoavel()
    {
        using var stranger = _test.CreateBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync("/api/photo", new ByteArrayContent(Photo))).StatusCode);

        await PairAsync();
        using var phone = _test.CreateBrowser(_cookies);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.PostAsync("/api/photo", new ByteArrayContent("<html>oi</html>"u8.ToArray()))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await phone.PostAsync("/api/photo", new ByteArrayContent([]))).StatusCode);
        // Pergunta antes de mandar: o PC recusa pelo tamanho anunciado, sem receber nada.
        using var huge = new HttpRequestMessage(HttpMethod.Post, "/api/photo") { Content = new ByteArrayContent(new byte[ThemePhoto.MaxBytes + 1]) };
        huge.Headers.ExpectContinue = true;
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await phone.SendAsync(huge)).StatusCode);

        using var elsewhere = _test.CreateBrowser(_cookies);
        elsewhere.DefaultRequestHeaders.Remove("Origin");
        elsewhere.DefaultRequestHeaders.Add("Origin", "https://site-malicioso.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await elsewhere.PostAsync("/api/photo", new ByteArrayContent(Photo))).StatusCode);
    }

    /// <summary>O limite maior da foto não pode valer para o resto.</summary>
    [Fact]
    public async Task Outros_envios_continuam_pequenos()
    {
        using var browser = _test.CreateBrowser(_cookies);
        var big = new StringContent($"{{\"pin\":\"{new string('1', 100_000)}\"}}", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await browser.PostAsync("/api/pair", big)).StatusCode);
    }

    [Fact]
    public async Task Celular_ve_o_aplicativo_mas_nao_onde_ele_esta()
    {
        _test.Runtime.Apps.Choose([new AppChoice("Navegador", @"C:\Programas\navegador.exe", FakeMedia.Cover(3))]);
        await PairAsync();
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        var layout = await ReceiveAsync(socket, "layout");
        var live = await ReceiveAsync(socket, "live");
        Assert.Contains("Navegador", layout.GetRawText());
        Assert.DoesNotContain("navegador.exe", layout.GetRawText() + live.GetRawText());
        Assert.DoesNotContain(_test.Runtime.Apps.All[0].Id, layout.GetRawText() + live.GetRawText());

        var button = _test.Runtime.Config.Current.Pages[0].Buttons.Single(button => button.Name == "Navegador").Id;
        var icon = live.GetProperty("buttons").GetProperty(button).GetProperty("iconImage").GetString();
        using var stranger = _test.CreateBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(icon)).StatusCode);
        using var phone = _test.CreateBrowser(_cookies);
        Assert.Equal(FakeMedia.Cover(3).Content, await phone.GetByteArrayAsync(icon));

        // O pedido leva só o botão: o que vier a mais é ignorado.
        await SendAsync(socket, new { type = "press", seq = 1, button, app = "cmd.exe", target = "cmd.exe" });
        Assert.True((await ReceiveAsync(socket, "result")).GetProperty("ok").GetBoolean());
        Assert.Equal([@"C:\Programas\navegador.exe"], _test.Desktop.Opened);
        Assert.True(_test.Runtime.Live.Buttons[button].Open);
    }

    [Fact]
    public async Task Edicao_feita_em_um_celular_chega_ao_outro()
    {
        await PairAsync();
        using var first = CreateSocket(_test.Origin);
        using var second = CreateSocket(_test.Origin);
        foreach (var socket in new[] { first, second })
        {
            await ConnectAsync(socket);
            await ReceiveAsync(socket, "layout");
        }
        await SendAsync(first, new { type = "edit", seq = 9, edit = new { kind = "createPage", name = "Jogos" } });

        var result = await ReceiveAsync(first, "result");
        Assert.Equal((9, true), (result.GetProperty("seq").GetInt32(), result.GetProperty("ok").GetBoolean()));
        var page = (await ReceiveAsync(second, "layout")).GetProperty("pages")[1];
        Assert.Equal(("Jogos", result.GetProperty("id").GetString()), (page.GetProperty("name").GetString(), page.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Tema_escolhido_em_um_celular_chega_ao_outro()
    {
        await PairAsync();
        using var first = CreateSocket(_test.Origin);
        using var second = CreateSocket(_test.Origin);
        foreach (var socket in new[] { first, second })
        {
            await ConnectAsync(socket);
            Assert.Equal("black", (await ReceiveAsync(socket, "layout")).GetProperty("theme").GetString());
        }
        await SendAsync(first, new { type = "edit", seq = 1, edit = new { kind = "setTheme", theme = "white" } });
        Assert.True((await ReceiveAsync(first, "result")).GetProperty("ok").GetBoolean());
        Assert.Equal("white", (await ReceiveAsync(second, "layout")).GetProperty("theme").GetString());
    }

    /// <summary>O celular só devolve um código da lista. Qualquer descrição de ação que ele invente é ignorada.</summary>
    [Fact]
    public async Task Celular_nao_consegue_inventar_o_que_uma_tecla_faz()
    {
        _test.Runtime.Apps.Choose([new AppChoice("Navegador", @"C:\Programas\navegador.exe", null)]);
        await PairAsync();
        using var socket = CreateSocket(_test.Origin);
        await ConnectAsync(socket);
        await SendAsync(socket, new { type = "catalog", seq = 1 });
        var catalog = await ReceiveAsync(socket, "catalog");
        Assert.DoesNotContain("navegador.exe", catalog.GetRawText());
        Assert.Equal("Música e vídeo", catalog.GetProperty("buttons").GetProperty("spotify-next").GetProperty("group").GetString());
        var key = catalog.GetProperty("groups").EnumerateArray().Single(group => group.GetProperty("name").GetString() == "Aplicativos")
            .GetProperty("actions")[0].GetProperty("key").GetString();

        await SendAsync(socket, new
        {
            type = "edit",
            seq = 2,
            edit = new
            {
                kind = "createButton", page = "main", name = "Oi", icon = "app", color = "#ff0000", action = key,
                target = "cmd.exe", command = "cmd.exe", app = new { target = "cmd.exe" }, id = "spotify-next",
            },
        });
        var created = (await ReceiveAsync(socket, "result")).GetProperty("id").GetString()!;
        Assert.NotEqual("spotify-next", created);
        await SendAsync(socket, new { type = "press", seq = 3, button = created });
        Assert.True((await ReceiveAsync(socket, "result")).GetProperty("ok").GetBoolean());
        Assert.Equal([@"C:\Programas\navegador.exe"], _test.Desktop.Opened);

        // Uma ação descrita, no lugar do código: a mensagem inteira é descartada.
        await SendAsync(socket, new { type = "edit", seq = 4, edit = new { kind = "changeButton", id = created, name = "Oi", icon = "app", color = "#ff0000", action = new { type = "app", app = "cmd.exe" } } });
        await SendAsync(socket, new { type = "ping", seq = 5 });
        await ReceiveAsync(socket, "pong");
        Assert.DoesNotContain("cmd.exe", string.Concat(Directory.GetFiles(_test.Folder, "*.json").Select(File.ReadAllText)));
    }

    /// <summary>Um WebP não precisa estar completo para o servidor: só o começo é conferido.</summary>
    private static readonly byte[] Photo = [.. "RIFF"u8, 9, 0, 0, 0, .. "WEBP"u8, .. new byte[100_000]];

    private static async Task<string> SendPhotoAsync(HttpClient phone, byte[] photo) =>
        (await ReadJsonAsync((await phone.PostAsync("/api/photo", new ByteArrayContent(photo))).EnsureSuccessStatusCode())).GetProperty("id").GetString()!;

    private async Task PairAsync()
    {
        using var browser = _test.CreateBrowser(_cookies);
        (await SendPinAsync(browser)).EnsureSuccessStatusCode();
    }

    private Task<HttpResponseMessage> SendPinAsync(HttpClient browser, string? pin = null) =>
        browser.PostAsJsonAsync("/api/pair", new { pin = pin ?? _test.Runtime.Pairing.Pin, device = "Celular de teste" });

    private static async Task<JsonElement> SessionAsync(HttpClient browser) =>
        await browser.GetFromJsonAsync<JsonElement>("/api/session");

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private ClientWebSocket CreateSocket(string origin)
    {
        var socket = new ClientWebSocket();
        socket.Options.Cookies = _cookies;
        socket.Options.Proxy = null;
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.SetRequestHeader("Origin", origin);
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) => _test.ValidateWithMeuDeckAuthority(certificate);
        return socket;
    }

    private Task ConnectAsync(ClientWebSocket socket, string path = "/ws") =>
        socket.ConnectAsync(new Uri($"wss://127.0.0.1:{_test.Runtime.Server.Port}{path}"), Timeout());

    private static Task SendAsync(ClientWebSocket socket, object message) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, Timeout());

    private static async Task<JsonElement> ReceiveAsync(ClientWebSocket socket, string type)
    {
        var buffer = new byte[32_000];
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, Timeout());
            Assert.Equal(WebSocketMessageType.Text, received.MessageType);
            var message = JsonDocument.Parse(buffer.AsMemory(0, received.Count)).RootElement;
            if (message.GetProperty("type").GetString() == type) return message;
        }
    }

    private static async Task<WebSocketCloseStatus?> WaitForCloseAsync(ClientWebSocket socket)
    {
        var buffer = new byte[32_000];
        while ((await socket.ReceiveAsync(buffer, Timeout())).MessageType != WebSocketMessageType.Close) { }
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, Timeout());
        return socket.CloseStatus;
    }

    private async Task<string> SendPlainHttpAsync(string host)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _test.Runtime.Server.Port, Timeout());
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET / HTTP/1.1\r\nHost: {host}\r\n\r\n"), Timeout());
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(Timeout());
    }

    private static async Task UntilAsync(Func<bool> check)
    {
        var limit = Timeout();
        while (!check()) await Task.Delay(20, limit);
    }

    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token;
}
