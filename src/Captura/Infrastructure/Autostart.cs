using System.Runtime.InteropServices;

namespace Captura.Infrastructure;

/// <summary>
/// Início com o Windows por um atalho na pasta Inicializar (aparece em Configurações > Apps >
/// Inicialização). Não usa a chave Run: aberto pelo Claude (app MSIX), o processo grava o
/// HKCU num registro virtual que o Windows não lê no logon; a pasta Inicializar é real.
/// </summary>
internal static class Autostart
{
    /// <summary>Onde o tools\publicar.ps1 instala a versão de uso.</summary>
    public static string InstallDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Captura");

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), $"{AppInfo.Name}.lnk");

    /// <summary>O atalho do tempo em que o app se chamava Captura.</summary>
    private static string OldShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), $"{AppInfo.OldName}.lnk");

    /// <summary>Só a cópia instalada cria o atalho; a de desenvolvimento nunca.</summary>
    public static bool IsInstalledCopy =>
        Environment.ProcessPath is { } exe && string.Equals(Path.GetDirectoryName(exe), InstallDir, StringComparison.OrdinalIgnoreCase);

    public static void Apply(bool enabled)
    {
        if (!IsInstalledCopy)
            return;
        try
        {
            if (File.Exists(OldShortcutPath))
            {
                File.Delete(OldShortcutPath); // vira o atalho com o nome novo logo abaixo
                Log.Info($"Atalho antigo de início com o Windows removido ({OldShortcutPath})");
            }
            var exists = File.Exists(ShortcutPath);
            if (enabled && !exists)
            {
                CreateShortcut(ShortcutPath, Environment.ProcessPath!, "", $"{AppInfo.Name}: captura de tela");
                Log.Info($"Início com o Windows ligado ({ShortcutPath})");
            }
            else if (!enabled && exists)
            {
                File.Delete(ShortcutPath);
                Log.Info("Início com o Windows desligado");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao ajustar o início com o Windows", ex);
        }
    }

    /// <summary>Cria um atalho (.lnk) para <paramref name="target"/>, com argumentos e o ícone do próprio programa.</summary>
    internal static void CreateShortcut(string path, string target, string arguments, string description)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell indisponível");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = target;
            link.Arguments = arguments;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            link.Description = description;
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
