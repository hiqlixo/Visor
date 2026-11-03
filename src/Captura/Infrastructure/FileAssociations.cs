using Captura.Native;
using Microsoft.Win32;

namespace Captura.Infrastructure;

/// <summary>
/// Põe o Captura no "Abrir com" das imagens e em Configurações > Aplicativos > Aplicativos
/// padrão. Só grava no HKCU e não muda o app padrão de nada: essa escolha fica com o usuário
/// (o Windows nem deixa um programa fazer isso sozinho). Roda na cópia instalada, que o
/// publicar.ps1 abre pelo Explorer, fora do registro virtual do Claude.
/// </summary>
internal static class FileAssociations
{
    private const string ProgId = "Captura.Imagem";
    private const string CapabilitiesKey = @"Software\Captura\Capabilities";

    /// <summary>Muda quando a lista abaixo (ou o nome) muda, para regravar no próximo início.</summary>
    private const string Revision = "2";

    public static readonly string[] Extensions =
    [
        ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".tif", ".tiff",
        ".webp", ".heic", ".heif", ".avif", ".jxl", ".ico",
    ];

    public static void Register(string exe)
    {
        var command = $"\"{exe}\" \"%1\"";
        try
        {
            using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            using (var current = classes.OpenSubKey(ProgId))
            {
                using var open = current?.OpenSubKey(@"shell\open\command");
                if (open?.GetValue(null) as string == command && current?.GetValue("CapturaRevision") as string == Revision)
                    return; // já está tudo certo
            }

            using (var prog = classes.CreateSubKey(ProgId))
            {
                prog.SetValue(null, "Arquivo de imagem");
                prog.SetValue("CapturaRevision", Revision);
                using (var icon = prog.CreateSubKey("DefaultIcon"))
                    icon.SetValue(null, $"\"{exe}\",0");
                using (var open = prog.CreateSubKey(@"shell\open\command"))
                    open.SetValue(null, command);
            }
            foreach (var extension in Extensions)
            {
                using var openWith = classes.CreateSubKey($@"{extension}\OpenWithProgids");
                openWith.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
            }
            using (var app = classes.CreateSubKey(@"Applications\Captura.exe"))
            {
                app.SetValue("FriendlyAppName", AppInfo.Name);
                using (var open = app.CreateSubKey(@"shell\open\command"))
                    open.SetValue(null, command);
                using var types = app.CreateSubKey("SupportedTypes");
                foreach (var extension in Extensions)
                    types.SetValue(extension, "");
            }
            using (var capabilities = Registry.CurrentUser.CreateSubKey(CapabilitiesKey))
            {
                capabilities.SetValue("ApplicationName", AppInfo.Name);
                capabilities.SetValue("ApplicationDescription", "Captura de tela e visualizador de imagens");
                using var associations = capabilities.CreateSubKey("FileAssociations");
                foreach (var extension in Extensions)
                    associations.SetValue(extension, ProgId);
            }
            using (var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                registered.SetValue("Captura", CapabilitiesKey);
            // O Windows guarda o nome que mostra no "Abrir com" num cache; sem isto, ficaria o antigo.
            using (var names = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache"))
                names.SetValue($"{exe}.FriendlyAppName", AppInfo.Name);

            NativeMethods.SHChangeNotify(NativeMethods.ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
            Log.Info($"{AppInfo.Name} registrado no \"Abrir com\" para {Extensions.Length} tipos de imagem ({exe})");
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao registrar o {AppInfo.Name} no \"Abrir com\"", ex);
        }
    }
}
