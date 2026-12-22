using System.Text.Json;
using Visor.Capture;

namespace Visor.Infrastructure;

/// <summary>Estado que o app guarda sozinho entre execuções (%LOCALAPPDATA%\Programs\Visor\dados\state.json).</summary>
internal sealed class AppState
{
    private static readonly string FilePath = Path.Combine(AppPaths.DataDir, "state.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Última área capturada, para "repetir última área".</summary>
    public PixelRect? LastArea { get; set; }

    /// <summary>Atalhos indisponíveis já avisados, para não repetir o aviso a cada início.</summary>
    public string HotkeyWarning { get; set; } = "";

    /// <summary>A cor própria do editor (a 7ª da barra), "#RRGGBB"; null até escolherem uma.</summary>
    public string? EditorColor { get; set; }

    /// <summary>Quando a lista das capturas recentes foi limpa (só as mais novas aparecem); null = todas.</summary>
    public DateTime? RecentClearedAt { get; set; }

    /// <summary>A lupa da seleção foi escondida com L (continua assim nas próximas seleções).</summary>
    public bool LoupeHidden { get; set; }

    /// <summary>O último quadro branco aberto (reabre nele); null até abrirem um.</summary>
    public string? LastBoard { get; set; }

    /// <summary>O aviso de como usar o modo de desenho na tela já apareceu (só na primeira vez).</summary>
    public bool InkHelpShown { get; set; }

    /// <summary>A versão mais nova vista em Releases ("2.8.0"); vazio até a primeira resposta (ver <see cref="UpdateCheck"/>).</summary>
    public string UpdateLatest { get; set; } = "";

    /// <summary>A última versão nova já avisada na bandeja, para avisar uma vez só.</summary>
    public string UpdateNotified { get; set; } = "";

    /// <summary>Quando o GitHub respondeu pela última vez (UTC); null = nunca.</summary>
    public DateTime? UpdateCheckedAt { get; set; }

    /// <summary>O instalador da <see cref="UpdateLatest"/>; null se o GitHub não deu com o que conferir o arquivo.</summary>
    public UpdatePackage? UpdatePackage { get; set; }

    /// <summary>A versão que o instalador está pondo no lugar desta; o Visor novo lê ao abrir, diz se deu certo e limpa.</summary>
    public string UpdateAttempt { get; set; } = "";

    /// <summary>A versão que não deu para instalar sozinho: só avisa, sem tentar de novo.</summary>
    public string UpdateFailed { get; set; } = "";

    public static AppState Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath), Json) ?? new AppState();
        }
        catch (Exception ex)
        {
            Log.Error("state.json inválido, começando do zero", ex);
        }
        return new AppState();
    }

    public void Save()
    {
        try
        {
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar state.json", ex);
        }
    }
}
