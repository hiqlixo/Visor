namespace Visor.Infrastructure;

/// <summary>
/// O nome do app. Até 02/11/2026 era "Captura" em tudo; até a 1.9.4 o nome que aparecia já era
/// "Visor", mas o .exe, as pastas, o namespace e o registro continuavam Captura. Desde a 2.0.0
/// (30/11/2026) é Visor por dentro também. Palavras comuns como "Capturar área" e "Pasta das
/// capturas" ficam: são a palavra, não o nome do app.
/// </summary>
internal static class AppInfo
{
    public const string Name = "Visor";

    /// <summary>O nome antigo, para limpar o que as versões anteriores deixaram (atalhos, registro).</summary>
    public const string OldName = "Captura";

    /// <summary>Onde as versões até a 1.9.4 se instalavam (%LOCALAPPDATA%\Programs\Captura\Captura.exe).</summary>
    public static string OldExe { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", OldName, OldName + ".exe");
}
