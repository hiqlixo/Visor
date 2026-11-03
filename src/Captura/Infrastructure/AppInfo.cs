namespace Captura.Infrastructure;

/// <summary>
/// O nome que a pessoa vê: "Visor" desde 02/11/2026 (antes era "Captura"). Por dentro (Captura.exe,
/// as pastas em Programs\Captura, o registro, o namespace) continua Captura, para não migrar dados
/// nem entradas do Windows. Palavras comuns como "Capturar área" e "Pasta das capturas" ficam.
/// </summary>
internal static class AppInfo
{
    public const string Name = "Visor";

    /// <summary>O nome antigo, para trocar atalhos criados por versões anteriores.</summary>
    public const string OldName = "Captura";
}
