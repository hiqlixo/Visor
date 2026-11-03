using System.Diagnostics;
using System.Windows.Media.Imaging;
using Captura.Editor;
using Captura.Infrastructure;

namespace Captura.Output;

/// <summary>Destinos de uma captura em arquivo. A área de transferência fica em <see cref="NativeClipboard"/>.</summary>
internal static class CaptureOutput
{
    /// <summary>
    /// Formato dos arquivos das capturas (".png" ou ".jpg"), das configurações: vale para as capturas salvas
    /// e para o arquivo que vai quando se arrasta a miniatura ou o editor. A área de transferência sempre leva PNG.
    /// </summary>
    public static string Extension { get; set; } = ".png";

    /// <summary>Qualidade dos JPEG das capturas (das configurações). Fotos abertas do PC continuam com a do editor.</summary>
    public static int JpegQuality { get; set; } = 90;

    public static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Grava a captura na pasta, com a data e a hora no nome, no formato de <see cref="Extension"/> e com a
    /// qualidade de <see cref="JpegQuality"/> (ou as passadas). Com o <paramref name="png"/> já codificado, o PNG não é refeito.
    /// </summary>
    public static string SaveFile(BitmapSource bitmap, string folder, byte[]? png = null, string? extension = null, int? quality = null)
    {
        extension ??= Extension;
        var data = extension == ".jpg" ? ImageFiles.Encode(bitmap, "captura.jpg", quality: quality ?? JpegQuality) : png ?? EncodePng(bitmap);
        Directory.CreateDirectory(folder);
        var name = $"Captura {DateTime.Now:yyyy-MM-dd HH.mm.ss}";
        var path = Path.Combine(folder, name + extension);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{name} ({i}){extension}");
        File.WriteAllBytes(path, data);
        return path;
    }

    /// <summary>A imagem mais nova da pasta, em qualquer formato ("Editar a última captura").</summary>
    public static string? Latest(string folder)
    {
        var directory = new DirectoryInfo(folder);
        return directory.Exists
            ? directory.EnumerateFiles().Where(f => ImageFiles.IsImage(f.FullName)).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName
            : null;
    }

    /// <summary>Abre a pasta no Explorer com o arquivo selecionado.</summary>
    public static void RevealInExplorer(string file)
    {
        try
        {
            Process.Start("explorer.exe", $"/select,\"{file}\"");
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui mostrar {file} no Explorer", ex);
        }
    }

    /// <summary>Abre a pasta no Explorer (criando, se ainda não existe).</summary>
    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui abrir {folder}", ex);
        }
    }
}
