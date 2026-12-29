using System.Text.Json;

namespace MeuDeck.Core.Obs;

/// <summary>Como falar com o OBS deste PC, ou por que não dá.</summary>
public abstract record ObsSettings
{
    private const int DefaultPort = 4455;

    private static readonly JsonSerializerOptions ObsJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public sealed record NotFound : ObsSettings;

    public sealed record ServerDisabled : ObsSettings;

    /// <param name="Password">Nulo se o OBS estiver configurado para não pedir senha.</param>
    public sealed record Ready(int Port, string? Password) : ObsSettings
    {
        /// <summary>Sem a senha, para ela nunca ir parar em um registro.</summary>
        public override string ToString() => $"porta {Port}";
    }

    /// <summary>
    /// Lê a configuração que o próprio OBS guarda. A senha é usada na hora de conectar e não é
    /// copiada para lugar nenhum: se ela mudar no OBS, a próxima conexão já usa a nova.
    /// </summary>
    /// <param name="obsFolder">Pasta de dados do OBS; no Windows, %AppData%\obs-studio.</param>
    public static ObsSettings Read(string obsFolder)
    {
        try
        {
            var current = Path.Combine(obsFolder, "plugin_config", "obs-websocket", "config.json");
            if (File.Exists(current)) return FromJson(File.ReadAllText(current));

            // Até a versão 30, ficava junto com o resto das configurações do OBS.
            var older = Path.Combine(obsFolder, "global.ini");
            if (File.Exists(older)) return FromIni(File.ReadLines(older));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // O OBS pode estar gravando o arquivo agora; a próxima tentativa lê de novo.
        }
        return new NotFound();
    }

    internal static ObsSettings FromJson(string json)
    {
        var config = JsonSerializer.Deserialize<ObsWebSocketConfig>(json, ObsJson) ?? new ObsWebSocketConfig();
        return Create(config);
    }

    internal static ObsSettings FromIni(IEnumerable<string> lines)
    {
        var values = lines
            .SkipWhile(line => line.Trim() != "[OBSWebSocket]").Skip(1)
            .TakeWhile(line => !line.TrimStart().StartsWith('['))
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .GroupBy(parts => parts[0].Trim(), parts => parts[1].Trim())
            .ToDictionary(group => group.Key, group => group.Last());
        return Create(new ObsWebSocketConfig(
            ServerEnabled: values.GetValueOrDefault("ServerEnabled") == "true",
            ServerPort: int.TryParse(values.GetValueOrDefault("ServerPort"), out var port) ? port : DefaultPort,
            AuthRequired: values.GetValueOrDefault("AuthRequired") != "false",
            ServerPassword: values.GetValueOrDefault("ServerPassword")));
    }

    private static ObsSettings Create(ObsWebSocketConfig config) =>
        config.ServerEnabled
            ? new Ready(config.ServerPort, config.AuthRequired ? config.ServerPassword : null)
            : new ServerDisabled();

    /// <summary>O config.json do obs-websocket. O que faltar fica como o OBS deixaria.</summary>
    private sealed record ObsWebSocketConfig(
        bool ServerEnabled = false, int ServerPort = DefaultPort, bool AuthRequired = true, string? ServerPassword = null);
}
