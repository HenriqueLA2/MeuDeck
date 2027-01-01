using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace MeuDeck.Core.Server;

/// <summary>Entrega o painel do celular, que vai embutido no executável.</summary>
internal sealed class PanelFiles
{
    private const string ResourcePrefix = "painel/";

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".webp"] = "image/webp",
        [".png"] = "image/png",
        [".woff2"] = "font/woff2",
        [".webmanifest"] = "application/manifest+json",
        [".txt"] = "text/plain; charset=utf-8",
    };

    private readonly Dictionary<string, PanelFile> _files;

    public PanelFiles()
    {
        var assembly = typeof(PanelFiles).Assembly;
        var contents = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToDictionary(name => "/" + name[ResourcePrefix.Length..].Replace('\\', '/'), name => Read(assembly, name));

        Version = Fingerprint([.. contents.Values.SelectMany(bytes => bytes)]);
        // Preenche a versão e a lista de arquivos que o celular guarda para abrir sem o PC.
        var placeholders = new Dictionary<string, string>
        {
            ["{{version}}"] = Version,
            // Os textos de licença ficam no PC: não há por que cada celular guardar uma cópia.
            ["{{files}}"] = string.Join(' ', contents.Keys.Except(["/index.html", "/sw.js"]).Where(path => !path.EndsWith(".txt")).Prepend("/")),
        };
        _files = contents.ToDictionary(item => item.Key, item => CreateFile(item.Key, item.Value, placeholders));
        _files["/"] = _files["/index.html"];
    }

    /// <summary>Muda quando qualquer arquivo do painel muda; o celular usa para saber se deve recarregar.</summary>
    public string Version { get; }

    public async Task<bool> TryServeAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)) return false;
        if (!_files.TryGetValue(context.Request.Path.Value ?? "", out var file)) return false;

        var response = context.Response;
        response.Headers.ETag = file.ETag;
        // O celular pergunta se mudou a cada abertura: depois de trocar o .exe, o painel novo aparece.
        response.Headers.CacheControl = "no-cache";
        if (context.Request.Headers.IfNoneMatch == file.ETag)
        {
            response.StatusCode = StatusCodes.Status304NotModified;
            return true;
        }
        response.ContentType = file.ContentType;
        response.ContentLength = file.Content.Length;
        if (HttpMethods.IsGet(context.Request.Method)) await response.Body.WriteAsync(file.Content, context.RequestAborted);
        return true;
    }

    private static PanelFile CreateFile(string path, byte[] content, Dictionary<string, string> placeholders)
    {
        if (path is "/index.html" or "/sw.js")
        {
            var text = placeholders.Aggregate(
                Encoding.UTF8.GetString(content), (current, item) => current.Replace(item.Key, item.Value));
            content = Encoding.UTF8.GetBytes(text);
        }
        return new PanelFile(content, ContentTypes[Path.GetExtension(path)], $"\"{Fingerprint(content)}\"");
    }

    private static string Fingerprint(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content))[..16];

    private static byte[] Read(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private sealed record PanelFile(byte[] Content, string ContentType, string ETag);
}
