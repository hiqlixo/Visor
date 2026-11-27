using System.Text.Json;
using Captura.Capture;

namespace Captura.Infrastructure;

/// <summary>Estado que o app guarda sozinho entre execuções (%LOCALAPPDATA%\Programs\Captura\dados\state.json).</summary>
internal sealed class AppState
{
    private static readonly string FilePath = Path.Combine(AppPaths.DataDir, "state.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Última área capturada, para "repetir última área".</summary>
    public PixelRect? LastArea { get; set; }

    /// <summary>Atalhos indisponíveis já avisados, para não repetir o aviso a cada início.</summary>
    public string HotkeyWarning { get; set; } = "";

    /// <summary>O atalho do "Enviar para" já foi criado uma vez (se o usuário apagar, não volta).</summary>
    public bool SendToCreated { get; set; }

    /// <summary>A cor própria do editor (a 7ª da barra), "#RRGGBB"; null até escolherem uma.</summary>
    public string? EditorColor { get; set; }

    /// <summary>Quando a lista das capturas recentes foi limpa (só as mais novas aparecem); null = todas.</summary>
    public DateTime? RecentClearedAt { get; set; }

    /// <summary>A lupa da seleção foi escondida com L (continua assim nas próximas seleções).</summary>
    public bool LoupeHidden { get; set; }

    /// <summary>O último quadro branco aberto (reabre nele); null até abrirem um.</summary>
    public string? LastBoard { get; set; }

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
