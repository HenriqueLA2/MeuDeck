using System.Text.RegularExpressions;
using MeuDeck.Core.Config;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Updates;

/// <summary>Uma versão publicada depois desta.</summary>
public sealed record NewVersion(Version Number)
{
    public string Name => Number.ToString(3);

    /// <summary>Onde estão o arquivo e o que mudou.</summary>
    public string Page => $"{UpdateChecker.ReleasesPage}/tag/v{Name}";
}

/// <param name="Enabled">A pessoa quer saber quando sair uma versão nova.</param>
/// <param name="CheckedAt">Última vez em que o GitHub respondeu.</param>
/// <param name="Latest">Versão mais nova que ele informou.</param>
/// <param name="Announced">Versão de que a pessoa já foi avisada.</param>
internal sealed record UpdateState(
    int Version, bool Enabled = true, DateTimeOffset? CheckedAt = null, string? Latest = null, string? Announced = null);

/// <summary>
/// Pergunta ao GitHub, uma vez por dia, qual é a última versão. É a única conversa do MeuDeck com a internet: abre a
/// mesma página que qualquer visitante abriria, sem dizer nada sobre a pessoa, o PC, o painel ou a versão em uso.
/// Só avisa: baixar e trocar o arquivo continua sendo decisão dela.
/// </summary>
public sealed partial class UpdateChecker : IDisposable
{
    public const string ReleasesPage = "https://github.com/HenriqueLA2/MeuDeck/releases";

    private const int CurrentVersion = 1;
    /// <summary>Ao ligar o PC, a internet leva um tempo para voltar.</summary>
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Version _running;
    private readonly JsonFile<UpdateState> _file;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private UpdateState _state;
    private bool _isChecking;

    /// <param name="handler">Por onde sair para a internet; os testes usam um de mentira.</param>
    public UpdateChecker(string path, Version running, HttpMessageHandler handler, TimeProvider time, ILogger<UpdateChecker> logger)
    {
        (_running, _time, _logger) = (running, time, logger);
        _file = new JsonFile<UpdateState>(path, CurrentVersion, logger);
        _state = Load();
        _http = new HttpClient(handler) { Timeout = Patience };
        _timer = time.CreateTimer(_ => _ = RunAsync(), null, FirstCheck, Pause);
    }

    /// <summary>A versão mais nova que esta, se o GitHub já informou alguma.</summary>
    public NewVersion? Available =>
        IsEnabled && Version.TryParse(_state.Latest, out var latest) && latest > _running ? new NewVersion(latest) : null;

    public bool IsEnabled
    {
        get => _state.Enabled;
        set
        {
            if (value == _state.Enabled) return;
            Update(state => state with { Enabled = value });
            Changed?.Invoke();
            if (value) _ = RunAsync();
        }
    }

    /// <summary>A opção mudou ou apareceu uma versão nova.</summary>
    public event Action? Changed;

    /// <summary>Hora de avisar a pessoa. Acontece uma única vez por versão.</summary>
    public event Action<NewVersion>? Found;

    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };

    public void Dispose()
    {
        _timer.Dispose();
        _http.Dispose();
    }

    private UpdateState Load()
    {
        try
        {
            return _file.Load() ?? new UpdateState(CurrentVersion);
        }
        catch (DataFileException ex)
        {
            // Nada disto é motivo para o painel não abrir. Sem saber o que a pessoa escolheu, o app não pergunta nada.
            _logger.LogWarning(ex, "Não deu para ler as opções de atualização.");
            return new UpdateState(CurrentVersion, Enabled: false);
        }
    }

    private async Task RunAsync()
    {
        if (!IsEnabled) return;
        await CheckIfDueAsync();
        Announce(); // também a que ficou sabendo da outra vez em que o PC esteve ligado
    }

    private async Task CheckIfDueAsync()
    {
        lock (_gate)
        {
            // Um relógio que já esteve adiantado não pode deixar a próxima pergunta para daqui a anos.
            if (_isChecking || (_time.GetUtcNow() - _state.CheckedAt)?.Duration() < Interval) return;
            _isChecking = true;
        }
        try
        {
            var latest = await AskAsync();
            Update(state => state with { CheckedAt = _time.GetUtcNow(), Latest = latest ?? state.Latest });
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ObjectDisposedException)
        {
            // Sem internet, ou o app fechando: fica para daqui a pouco.
            _logger.LogInformation("Não deu para perguntar se há versão nova: {Motivo}", ex.Message);
        }
        finally
        {
            _isChecking = false;
        }
    }

    /// <summary>A página "latest" leva à da última versão. Basta ver para onde, sem baixar nada.</summary>
    private async Task<string?> AskAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ReleasesPage}/latest");
        request.Headers.UserAgent.ParseAdd("MeuDeck"); // o GitHub recusa quem não diz um nome
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        return VersionPage().Match(response.Headers.Location?.OriginalString ?? "") is { Success: true } page ? page.Groups[1].Value : null;
    }

    private void Announce()
    {
        if (Available is not { } version || _state.Announced == version.Name) return;
        Update(state => state with { Announced = version.Name });
        _logger.LogInformation("Saiu a versão {Nova}; esta é a {Atual}.", version.Name, _running);
        Found?.Invoke(version);
    }

    private void Update(Func<UpdateState, UpdateState> change)
    {
        lock (_gate)
        {
            _state = change(_state);
            try
            {
                _file.Save(_state);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Não foi possível guardar as opções de atualização.");
            }
        }
    }

    [GeneratedRegex(@"^https://github\.com/HenriqueLA2/MeuDeck/releases/tag/v(\d{1,4}\.\d{1,4}\.\d{1,4})$")]
    private static partial Regex VersionPage();
}
