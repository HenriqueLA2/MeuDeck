using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeuDeck.Core.Config;

internal static class DeckJson
{
    /// <summary>Arquivos no disco: legíveis, com acentos preservados e tolerantes a edição manual.</summary>
    public static readonly JsonSerializerOptions File = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        // Campo ausente ou nulo vira erro de leitura, em vez de um null escondido no objeto.
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Para olhar um arquivo antes de lê-lo de verdade, com a mesma tolerância.</summary>
    public static readonly JsonDocumentOptions Tolerant = new()
    {
        AllowTrailingCommas = File.AllowTrailingCommas, CommentHandling = File.ReadCommentHandling,
    };

    /// <summary>A versão do formato, que todo arquivo do MeuDeck guarda em "version". Sem ela, zero.</summary>
    public static int VersionOf(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("version", out var found)
            && found.ValueKind == JsonValueKind.Number && found.TryGetInt32(out var version)
            ? version
            : 0;

    /// <summary>Mensagens trocadas com o celular.</summary>
    public static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };
}
