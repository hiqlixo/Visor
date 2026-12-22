using System.Net.Http;
using System.Text.Json;

namespace Visor.Infrastructure;

/// <summary>
/// Diz se há uma versão mais nova do app em Releases, no GitHub: um GET por dia, sem nada da pessoa nem do PC (nem a
/// versão instalada). Fora isto, o Visor só usa a internet para baixar o instalador (<see cref="Updater"/>). Quando perguntar e onde mostrar ficam no App; o que já se sabe mora no state.json, e o aviso aparece ao abrir
/// sem perguntar de novo.
/// </summary>
/// <param name="state">Guarda a última versão vista, quando foi a pergunta e qual versão já foi avisada.</param>
/// <param name="save">Grava o estado (os testes não gravam nada).</param>
/// <param name="current">A versão deste app.</param>
/// <param name="fetch">Busca o JSON da última versão; os testes trocam.</param>
internal sealed class UpdateCheck(AppState state, Action save, Version current, Func<Task<string>> fetch)
{
    /// <summary>A página da versão mais nova, com as notas e o instalador.</summary>
    public const string DownloadPage = "https://github.com/hiqlixo/visor/releases/latest";

    // Rascunhos e versões de teste não entram no "latest".
    private const string LatestRelease = "https://api.github.com/repos/hiqlixo/visor/releases/latest";

    /// <summary>Só se baixa daqui, diga o que disser a resposta.</summary>
    private const string DownloadPrefix = "https://github.com/hiqlixo/visor/releases/download/";

    /// <summary>O instalador tem ~55 MB; muito mais que isso não é ele.</summary>
    private const long MaxInstallerBytes = 500L * 1024 * 1024;

    private const string InstallerSuffix = "-instalador.exe";

    private static readonly TimeSpan Every = TimeSpan.FromDays(1);

    private readonly Version _current = Normalize(current);

    public UpdateCheck(AppState state, Action save)
        : this(state, save, typeof(UpdateCheck).Assembly.GetName().Version!, FetchAsync)
    {
    }

    /// <summary>Uma pergunta terminou, com ou sem versão nova, ou mudou o que está sendo feito (<see cref="Activity"/>).</summary>
    public event Action? Changed;

    /// <summary>O que está sendo feito com a versão nova ("Baixando… 40%"); null = nada. O App põe, as configurações mostram.</summary>
    public string? Activity
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            Changed?.Invoke();
        }
    }

    public string Current => _current.ToString();

    /// <summary>A versão mais nova que a deste app ("2.9.0"); null se não há, ou se ainda não se sabe.</summary>
    public string? Available => Parse(state.UpdateLatest) is { } latest && latest > _current ? latest.ToString() : null;

    /// <summary>O instalador da versão nova; null se não há versão nova ou se não há como conferir o arquivo dela.</summary>
    public UpdatePackage? Package => state.UpdatePackage is { } package && package.Version == Available ? package : null;

    /// <summary>A versão nova ainda não foi avisada na bandeja (cada versão avisa uma vez só).</summary>
    public bool ShouldNotify => Available is { } version && version != state.UpdateNotified;

    /// <summary>A última pergunta que teve resposta, na hora do PC.</summary>
    public DateTime? CheckedAt => state.UpdateCheckedAt?.ToLocalTime();

    /// <summary>Já passou um dia da última resposta (ou o relógio do PC voltou no tempo).</summary>
    public bool IsDue(DateTime utcNow) =>
        state.UpdateCheckedAt?.ToUniversalTime() is not { } last || utcNow - last >= Every || utcNow < last;

    public void MarkNotified()
    {
        state.UpdateNotified = Available ?? "";
        save();
    }

    /// <summary>Pergunta agora. False = não deu (sem internet, o GitHub fora do ar); o que já se sabia continua valendo.</summary>
    public async Task<bool> CheckAsync()
    {
        try
        {
            // Uma versão sem o instalador (ainda subindo) não tem o que baixar: fica como estava até a próxima vez.
            if (ReadRelease(await fetch()) is { } latest)
            {
                state.UpdateLatest = latest.Version.ToString();
                state.UpdatePackage = latest.Package;
            }
            state.UpdateCheckedAt = DateTime.UtcNow;
            save();
            Log.Info($"Versão mais nova conhecida: {(state.UpdateLatest.Length > 0 ? state.UpdateLatest : "nenhuma")} (esta é a {Current})");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            Log.Warn($"Não consegui procurar versão nova: {ex.Message}");
            return false;
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>A versão da resposta do GitHub, se ela tem o instalador pronto para baixar.</summary>
    internal static (Version Version, UpdatePackage? Package)? ReadRelease(string json)
    {
        using var document = JsonDocument.Parse(json);
        var release = document.RootElement;
        if (release.ValueKind != JsonValueKind.Object
            || !release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
            || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        if (Parse(tag.GetString()) is not { } version)
            return null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (Text(asset, "state") == "uploaded" && Text(asset, "name")?.EndsWith(InstallerSuffix, StringComparison.OrdinalIgnoreCase) == true)
                return (version, ReadPackage(asset, version));
        }
        return null;
    }

    /// <summary>De onde baixar e como conferir; null se falta algo ou não é o que se espera (aí a pessoa baixa pela página).</summary>
    private static UpdatePackage? ReadPackage(JsonElement asset, Version version)
    {
        const string algorithm = "sha256:";
        if (Text(asset, "browser_download_url") is not { } url || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)
            || Text(asset, "digest") is not { } digest || !digest.StartsWith(algorithm, StringComparison.Ordinal)
            || !asset.TryGetProperty("size", out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out var size) || size is <= 0 or > MaxInstallerBytes)
            return null;
        var hash = digest[algorithm.Length..];
        return hash.Length == 64 && hash.All(char.IsAsciiHexDigit) ? new UpdatePackage(version.ToString(), url, size, hash) : null;
    }

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>"v2.8.0" ou "2.8" → 2.8.0; null se não é um número de versão.</summary>
    internal static Version? Parse(string? text) =>
        Version.TryParse(text?.Trim().TrimStart('v', 'V'), out var version) ? Normalize(version) : null;

    /// <summary>Três números sempre: no .NET, 2.7.0.0 (a do .exe) é maior que 2.7.0 (a da tag).</summary>
    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));

    private static async Task<string> FetchAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name); // o GitHub recusa pedido sem User-Agent
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return await client.GetStringAsync(LatestRelease);
    }
}
