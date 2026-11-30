using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Visor.Infrastructure;

/// <summary>
/// Início com o Windows por um atalho na pasta Inicializar (aparece em Configurações > Apps >
/// Inicialização). Não usa a chave Run: aberto pelo Claude (app MSIX), o processo grava o
/// HKCU num registro virtual que o Windows não lê no logon; a pasta Inicializar é real.
/// O instalador cria o mesmo atalho (tarefa "Iniciar com o Windows").
/// </summary>
internal static class Autostart
{
    /// <summary>Onde o tools\publicar.ps1 instala a versão de uso.</summary>
    public static string InstallDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Visor");

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), $"{AppInfo.Name}.lnk");

    /// <summary>O atalho do tempo em que o app se chamava Captura.</summary>
    private static string OldShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), $"{AppInfo.OldName}.lnk");

    /// <summary>Só a cópia instalada cria o atalho; a de desenvolvimento nunca.</summary>
    public static bool IsInstalledCopy =>
        Environment.ProcessPath is { } exe && string.Equals(Path.GetDirectoryName(exe), InstallDir, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// O atalho da pasta Inicializar existe e abre esta cópia. É ele que diz se o início com o Windows
    /// está ligado: o app nunca recria sozinho um atalho que sumiu (quem apagou, um antivírus ou a
    /// pessoa, decidiu); só a chave das configurações, o comando <c>autostart</c> e o instalador criam.
    /// </summary>
    public static bool IsOn
    {
        get
        {
            if (!IsInstalledCopy)
                return false;
            try
            {
                return string.Equals(ShortcutTarget(ShortcutPath), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ShortcutTarget(OldShortcutPath), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Error("Falha ao ler o atalho de início com o Windows", ex);
                return false;
            }
        }
    }

    /// <summary>Cria ou apaga o atalho conforme a escolha da pessoa (só quando ela muda alguma coisa).</summary>
    public static void Apply(bool enabled)
    {
        if (!IsInstalledCopy)
            return;
        try
        {
            // O atalho com o nome antigo (Captura.lnk) e o que ainda abre a cópia antiga em Programs\Captura saem:
            // são da mesma escolha, feita numa versão anterior, e o de baixo os substitui.
            DeleteIfFor(OldShortcutPath, AppInfo.OldExe);
            DeleteIfFor(OldShortcutPath, Environment.ProcessPath!);
            DeleteIfFor(ShortcutPath, AppInfo.OldExe);
            var ours = string.Equals(ShortcutTarget(ShortcutPath), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            if (enabled && !ours)
            {
                CreateShortcut(ShortcutPath, Environment.ProcessPath!, "", $"{AppInfo.Name}: captura de tela");
                Log.Info($"Início com o Windows ligado ({ShortcutPath})");
            }
            else if (!enabled && ours)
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

    /// <summary>Desinstalação: apaga os atalhos de início com o Windows (o de agora e o do nome antigo) que abrem <paramref name="exe"/>.</summary>
    public static void Remove(string exe)
    {
        DeleteIfFor(ShortcutPath, exe);
        DeleteIfFor(OldShortcutPath, exe);
    }

    /// <summary>Apaga o atalho só se ele abre <paramref name="exe"/>: o de outra cópia do app fica.</summary>
    internal static void DeleteIfFor(string path, string exe)
    {
        try
        {
            if (string.Equals(ShortcutTarget(path), exe, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                Log.Info($"Atalho removido ({path})");
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao remover o atalho {path}", ex);
        }
    }

    /// <summary>O programa que o atalho abre (null se o atalho não existe).</summary>
    internal static string? ShortcutTarget(string path)
    {
        if (!File.Exists(path))
            return null;
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0); // STGM_READ
            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.ToString();
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>
    /// Cria um atalho (.lnk) para <paramref name="target"/>, com argumentos e o ícone do próprio programa.
    /// Pelo IShellLink do Shell, como o Explorer faz. Até a 1.9.3 era pelo WScript.Shell (o Windows Script
    /// Host, por COM tardio): o mesmo caminho dos scripts maliciosos que se instalam na pasta Inicializar, e
    /// um dos motivos prováveis da detecção heurística do Kaspersky em 30/11/2026.
    /// </summary>
    internal static void CreateShortcut(string path, string target, string arguments, string description)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(target);
            link.SetArguments(arguments);
            link.SetWorkingDirectory(Path.GetDirectoryName(target) ?? "");
            link.SetDescription(description);
            link.SetIconLocation(target, 0);
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    /// <summary>Os métodos na ordem da vtable (ShObjIdl_core.h); só os usados aqui são chamados.</summary>
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
