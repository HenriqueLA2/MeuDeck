using System.Net;
using MeuDeck.Core.Certificates;
using MeuDeck.Core.Images;
using MeuDeck.Core.Network;
using MeuDeck.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace MeuDeck.Core.Server;

/// <summary>Rotas usadas pelo painel do celular.</summary>
internal sealed class PanelEndpoints(
    string machineName, PanelFiles files, HostPolicy hosts, PairingService pairing, DeviceRegistry devices, PhoneRoutes routes,
    CertificateManager certificates, Func<string, PanelImage?> findImage, ThemePhoto photo, DeckHub hub)
{
    /// <summary>O prefixo __Host- faz o navegador exigir HTTPS e prender o cookie a este endereço.</summary>
    public const string CookieName = "__Host-meudeck";

    // 400 dias é o máximo que o Chrome aceita; cada visita renova o prazo.
    private static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(400);

    public void Map(WebApplication app)
    {
        app.Use(ProtectAsync);
        app.UseWebSockets();

        app.MapGet("/api/session", GetSession);
        app.MapPost("/api/pair", Pair);
        app.MapPost("/api/unpair", Unpair);
        app.MapGet("/api/images/{id}", GetImage);
        app.MapPost("/api/photo", ReceivePhotoAsync);
        app.MapGet("/certificate", DownloadCertificate);
        app.Map("/ws", OpenSocketAsync);
        // O padrão explícito inclui caminhos com extensão, como /app.js.
        app.MapFallback("{*path}", async context =>
        {
            if (!await files.TryServeAsync(context)) context.Response.StatusCode = StatusCodes.Status404NotFound;
        });
    }

    private async Task ProtectAsync(HttpContext context, RequestDelegate next)
    {
        if (!hosts.IsAllowedHost(context.Request.Host.Host))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        var changesSomething = !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method);
        if (changesSomething && !HostPolicy.IsFromPanel(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy =
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; "
            + $"connect-src 'self' wss://{context.Request.Host}; manifest-src 'self'; worker-src 'self'; "
            + "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers.CacheControl = "no-store";
        await next(context);
    }

    /// <summary>
    /// É a pergunta que o painel repete enquanto não conecta. Fechar a conexão depois de cada resposta impede que uma
    /// antiga, de antes de o Chrome esquecer a confirmação da pessoa, continue respondendo no lugar das novas, recusadas.
    /// </summary>
    private IResult GetSession(HttpContext context)
    {
        context.Response.Headers.Connection = "close";
        var device = Authenticate(context);
        if (device is not null) SetCookie(context, context.Request.Cookies[CookieName]!);
        return Results.Json(new
        {
            paired = device is not null,
            pc = machineName,
            retryAfterSeconds = SecondsLeft(pairing.LockedFor),
        });
    }

    private IResult Pair(HttpContext context, PairRequest request)
    {
        if (!PairingService.IsWellFormed(request.Pin)) return Results.BadRequest();
        if (Authenticate(context) is not null) return Results.NoContent();

        switch (pairing.TryPair(request.Pin!, request.Device, routes.Of(context.Connection.LocalIpAddress)))
        {
            case PairingResult.Paired paired:
                SetCookie(context, paired.Token);
                return Results.NoContent();
            case PairingResult.WrongPin wrong:
                return Results.Json(new { attemptsLeft = wrong.AttemptsLeft }, statusCode: StatusCodes.Status401Unauthorized);
            case PairingResult.Locked locked:
                var seconds = SecondsLeft(locked.Wait);
                context.Response.Headers.RetryAfter = seconds.ToString();
                return Results.Json(new { retryAfterSeconds = seconds }, statusCode: StatusCodes.Status429TooManyRequests);
            default:
                throw new InvalidOperationException("Resultado de autorização desconhecido.");
        }
    }

    private IResult Unpair(HttpContext context)
    {
        if (Authenticate(context) is { } device) pairing.Remove(device.Id);
        context.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/" });
        return Results.NoContent();
    }

    /// <summary>
    /// Capas de música e ícones de aplicativos. O endereço muda junto com a imagem, então o celular pode
    /// guardar cada uma. Exige a chave: o que a pessoa ouve ou usa não é da conta de outros aparelhos.
    /// </summary>
    private IResult GetImage(HttpContext context, string id)
    {
        if (Authenticate(context) is null) return Results.Unauthorized();
        if (findImage(id) is not { } image) return Results.NotFound();

        context.Response.Headers.CacheControl = "private, max-age=604800, immutable";
        return Results.Bytes(image.Content, image.ContentType);
    }

    /// <summary>
    /// Recebe a foto do tema Personalizado. É o único envio grande que o celular pode fazer, e por isso tem o próprio
    /// limite. Ela só passa a valer com um pedido de mudar o tema, que cita o identificador devolvido aqui.
    /// </summary>
    private async Task<IResult> ReceivePhotoAsync(HttpContext context, CancellationToken aborted)
    {
        if (Authenticate(context) is null) return Results.Unauthorized();
        if (context.Request.ContentLength is not (> 0 and <= ThemePhoto.MaxBytes and var length))
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        context.Features.GetRequiredFeature<IHttpMaxRequestBodySizeFeature>().MaxRequestBodySize = ThemePhoto.MaxBytes;
        try
        {
            var content = new byte[length];
            await context.Request.Body.ReadExactlyAsync(content, aborted);
            return photo.Receive(content) is { } image ? Results.Json(new { id = image.Id }) : Results.BadRequest();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            return Results.BadRequest(); // o celular saiu do Wi-Fi no meio do envio
        }
    }

    /// <summary>
    /// Só a parte pública do certificado, por isso não exige PIN. O tipo de conteúdo faz o Android
    /// reconhecer o arquivo na tela "Instalar um certificado".
    /// </summary>
    private IResult DownloadCertificate() =>
        Results.File(certificates.AuthorityFile, "application/x-x509-ca-cert", "MeuDeck.crt");

    private async Task OpenSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        if (!HostPolicy.IsFromPanel(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (Authenticate(context) is not { } device)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        // O servidor também verifica a conexão: um celular sem Wi-Fi some da lista em poucos segundos.
        using var socket = await context.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
        {
            KeepAliveInterval = TimeSpan.FromSeconds(8),
            KeepAliveTimeout = TimeSpan.FromSeconds(8),
        });
        await hub.RunAsync(
            socket, device, context.Connection.RemoteIpAddress ?? IPAddress.None, routes.Of(context.Connection.LocalIpAddress),
            files.Version, context.RequestAborted);
    }

    private PairedDevice? Authenticate(HttpContext context) => devices.Authenticate(context.Request.Cookies[CookieName]);

    private static void SetCookie(HttpContext context, string token) =>
        context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = CookieLifetime,
        });

    private static int SecondsLeft(TimeSpan wait) => (int)Math.Ceiling(wait.TotalSeconds);

    private sealed record PairRequest(string? Pin, string? Device);
}
