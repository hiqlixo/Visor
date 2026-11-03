namespace Captura.Infrastructure;

/// <summary>
/// Pastas e arquivos do app. Configurações, estado e log ficam em
/// %LOCALAPPDATA%\Programs\Captura\dados, junto da versão instalada. Uma pasta nova direto em
/// %LOCALAPPDATA% seria desviada para a cópia privada do pacote do Claude quando o app é
/// aberto por ele (MSIX); dentro de Programs, que já existe, não.
/// </summary>
internal static class AppPaths
{
    public static string DataDir { get; } = CreateDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Captura", "dados"));

    public static string SettingsFile { get; } = Path.Combine(DataDir, "settings.json");

    public static string LogFile { get; } = Path.Combine(DataDir, "captura.log");

    public static string DefaultSaveFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Capturas");

    private static string CreateDir(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}
