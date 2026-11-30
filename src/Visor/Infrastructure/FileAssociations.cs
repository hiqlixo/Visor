using Visor.Native;
using Microsoft.Win32;

namespace Visor.Infrastructure;

/// <summary>
/// Põe o Visor no "Abrir com" das imagens e em Configurações > Aplicativos > Aplicativos
/// padrão. Só grava no HKCU e não muda o app padrão de nada: essa escolha fica com o usuário
/// (o Windows nem deixa um programa fazer isso sozinho). Roda na cópia instalada, que o
/// publicar.ps1 abre pelo Explorer, fora do registro virtual do Claude.
/// Cada tipo tem um ProgId próprio, com o ícone dele (Tipos\&lt;id&gt;.ico ao lado do .exe, feito pelo
/// tools\gerar-icone.ps1): o Windows mostra esse ícone nos arquivos dos tipos em que o Visor é o padrão.
/// </summary>
internal static class FileAssociations
{
    /// <summary>Um tipo de imagem: o ProgId "Visor.&lt;id&gt;", o nome que o Explorer mostra e as extensões.</summary>
    internal sealed record ImageType(string Id, string Name, string[] Extensions)
    {
        public string ProgId => $"Visor.{Id}";

        /// <summary>O ProgId das versões até a 1.9.4, quando o app se chamava Captura por dentro.</summary>
        public string OldProgId => $"{AppInfo.OldName}.{Id}";
    }

    /// <summary>A mesma lista (ids e etiquetas) do tools\gerar-icone.ps1.</summary>
    internal static readonly ImageType[] Types =
    [
        new("png", "Imagem PNG", [".png"]),
        new("jpg", "Imagem JPEG", [".jpg", ".jpeg", ".jfif"]),
        new("gif", "Imagem GIF", [".gif"]),
        new("webp", "Imagem WebP", [".webp"]),
        new("heic", "Imagem HEIC", [".heic"]),
        new("heif", "Imagem HEIF", [".heif"]),
        new("avif", "Imagem AVIF", [".avif"]),
        new("jxl", "Imagem JPEG XL", [".jxl"]),
        new("bmp", "Imagem BMP", [".bmp"]),
        new("tiff", "Imagem TIFF", [".tif", ".tiff"]),
        new("ico", "Ícone", [".ico"]),
    ];

    public static readonly string[] Extensions = [.. Types.SelectMany(t => t.Extensions)];

    /// <summary>
    /// O que as versões anteriores deixaram no registro: até a revisão 2, um ProgId só para todas as imagens;
    /// até a 1.9.4 (revisão 3), um por tipo com o nome Captura.
    /// </summary>
    private static readonly string[] OldProgIds = [$"{AppInfo.OldName}.Imagem", .. Types.Select(t => t.OldProgId)];
    private const string CapabilitiesKey = @"Software\Visor\Capabilities";
    private const string OldAppKey = @"Software\Captura";

    /// <summary>Muda quando a lista acima (ou o nome) muda, para regravar no próximo início.</summary>
    private const string Revision = "4";

    /// <summary>O ícone do tipo, na pasta Tipos ao lado do .exe.</summary>
    internal static string IconFile(string exe, ImageType type) =>
        Path.Combine(Path.GetDirectoryName(exe)!, "Tipos", $"{type.Id}.ico");

    public static void Register(string exe)
    {
        var command = $"\"{exe}\" \"%1\"";
        try
        {
            using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            using (var current = classes.OpenSubKey(Types[0].ProgId))
            {
                using var open = current?.OpenSubKey(@"shell\open\command");
                if (open?.GetValue(null) as string == command && current?.GetValue("VisorRevision") as string == Revision)
                    return; // já está tudo certo
            }

            RemoveOldRegistration(classes);
            foreach (var type in Types)
            {
                var icon = IconFile(exe, type);
                using (var prog = classes.CreateSubKey(type.ProgId))
                {
                    prog.SetValue(null, type.Name);
                    prog.SetValue("VisorRevision", Revision);
                    using (var defaultIcon = prog.CreateSubKey("DefaultIcon"))
                        defaultIcon.SetValue(null, $"\"{(File.Exists(icon) ? icon : exe)}\",0");
                    using (var open = prog.CreateSubKey(@"shell\open\command"))
                        open.SetValue(null, command);
                }
                foreach (var extension in type.Extensions)
                {
                    using var openWith = classes.CreateSubKey($@"{extension}\OpenWithProgids");
                    openWith.SetValue(type.ProgId, Array.Empty<byte>(), RegistryValueKind.None);
                }
            }
            using (var app = classes.CreateSubKey(@"Applications\Visor.exe"))
            {
                app.SetValue("FriendlyAppName", AppInfo.Name);
                using (var open = app.CreateSubKey(@"shell\open\command"))
                    open.SetValue(null, command);
                using var supported = app.CreateSubKey("SupportedTypes");
                foreach (var extension in Extensions)
                    supported.SetValue(extension, "");
            }
            using (var capabilities = Registry.CurrentUser.CreateSubKey(CapabilitiesKey))
            {
                capabilities.SetValue("ApplicationName", AppInfo.Name);
                capabilities.SetValue("ApplicationDescription", "Captura de tela e visualizador de imagens");
                using var associations = capabilities.CreateSubKey("FileAssociations");
                foreach (var type in Types)
                {
                    foreach (var extension in type.Extensions)
                        associations.SetValue(extension, type.ProgId);
                }
            }
            using (var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                registered.SetValue(AppInfo.Name, CapabilitiesKey);
            // Não grava no MuiCache (o cache de nomes do Explorer): mexer nele é coisa de programa que apaga
            // rastros, e o nome certo já vem do FriendlyAppName acima e da descrição do .exe (Visor.csproj).

            NativeMethods.SHChangeNotify(NativeMethods.ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
            Log.Info($"{AppInfo.Name} registrado no \"Abrir com\" para {Extensions.Length} tipos de imagem, com o ícone de cada um ({exe})");
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao registrar o {AppInfo.Name} no \"Abrir com\"", ex);
        }
    }

    /// <summary>
    /// O registro das versões chamadas Captura sai: os ProgIds antigos (menos os que algum tipo escolheu como
    /// app padrão, porque o Windows não deixa um programa trocar essa escolha, e apagar deixaria esses arquivos
    /// sem programa), o "Captura.exe" do "Abrir com" e as chaves de Aplicativos padrão.
    /// </summary>
    private static void RemoveOldRegistration(RegistryKey classes)
    {
        var chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var extension in Extensions)
        {
            using var choice = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{extension}\UserChoice");
            if (choice?.GetValue("ProgId") is string progId)
                chosen.Add(progId);
        }
        foreach (var progId in OldProgIds.Where(p => !chosen.Contains(p)))
        {
            classes.DeleteSubKeyTree(progId, throwOnMissingSubKey: false);
            DeleteOpenWith(classes, progId);
        }
        classes.DeleteSubKeyTree($@"Applications\{AppInfo.OldName}.exe", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(OldAppKey, throwOnMissingSubKey: false);
        using var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true);
        registered?.DeleteValue(AppInfo.OldName, throwOnMissingValue: false);
    }

    private static void DeleteOpenWith(RegistryKey classes, string progId)
    {
        foreach (var extension in Extensions)
        {
            using var openWith = classes.OpenSubKey($@"{extension}\OpenWithProgids", writable: true);
            openWith?.DeleteValue(progId, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// Desinstalação: desfaz o <see cref="Register"/>, mas só se o registro ainda é desta cópia
    /// (o desinstalador de outra pasta não apaga o da cópia em uso).
    /// </summary>
    public static void Unregister(string exe)
    {
        var command = $"\"{exe}\" \"%1\"";
        try
        {
            using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
            if (classes is null)
                return;
            bool Ours(string progId)
            {
                using var open = classes.OpenSubKey($@"{progId}\shell\open\command");
                return open?.GetValue(null) as string == command;
            }
            if (!Ours(Types[0].ProgId))
                return; // nunca registrou, ou outra cópia registrou depois
            foreach (var progId in Types.Select(t => t.ProgId))
            {
                classes.DeleteSubKeyTree(progId, throwOnMissingSubKey: false);
                DeleteOpenWith(classes, progId);
            }
            classes.DeleteSubKeyTree(@"Applications\Visor.exe", throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(CapabilitiesKey, throwOnMissingSubKey: false);
            using (var parent = Registry.CurrentUser.OpenSubKey(@"Software\Visor"))
            {
                if (parent is { SubKeyCount: 0, ValueCount: 0 })
                    Registry.CurrentUser.DeleteSubKey(@"Software\Visor", throwOnMissingSubKey: false);
            }
            using (var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true))
                registered?.DeleteValue(AppInfo.Name, throwOnMissingValue: false);

            NativeMethods.SHChangeNotify(NativeMethods.ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
            Log.Info($"{AppInfo.Name} tirado do \"Abrir com\" ({exe})");
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao tirar o {AppInfo.Name} do \"Abrir com\"", ex);
        }
    }
}
