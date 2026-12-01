using System.Diagnostics;
using System.Windows.Media.Imaging;
using Visor.Editor;
using Visor.Infrastructure;

namespace Visor.Output;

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

    /// <summary>Modelo do nome dos arquivos das capturas (das configurações; ver <see cref="FileNameTemplate"/>).</summary>
    public static string NameTemplate { get; set; } = FileNameTemplate.Default;

    /// <summary>Um nome novo pelo modelo, sem extensão (também o padrão do "Salvar como" de uma captura sem arquivo).</summary>
    public static string NewName(string? program = null) => FileNameTemplate.Format(NameTemplate, DateTime.Now, program);

    /// <summary>
    /// O PNG da imagem, em qualquer thread se ela estiver congelada. Um <see cref="BitmapFrame"/> decodificado (o PNG
    /// da área de transferência, por exemplo) continua preso à thread do decodificador mesmo congelado: o
    /// <c>BitmapFrame.Create</c> lê os metadados dele e falhava na gravação do quadro em segundo plano. Por isso ele
    /// entra como uma cópia dos pixels, sem os metadados.
    /// </summary>
    public static byte[] EncodePng(BitmapSource bitmap)
    {
        if (bitmap is BitmapFrame)
            bitmap = PixelCopy(bitmap);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource PixelCopy(BitmapSource image)
    {
        var stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        var copy = BitmapSource.Create(image.PixelWidth, image.PixelHeight, image.DpiX, image.DpiY, image.Format, image.Palette, pixels, stride);
        copy.Freeze();
        return copy;
    }

    /// <summary>
    /// Grava a captura na pasta, com o nome do modelo (<see cref="NameTemplate"/>), no formato de <see cref="Extension"/>
    /// e com a qualidade de <see cref="JpegQuality"/> (ou os passados). Com o <paramref name="png"/> já codificado, o PNG
    /// não é refeito. Nome que já existe ganha " (2)", " (3)"…
    /// </summary>
    /// <param name="program">O programa da frente na hora da captura, para o {programa} do modelo.</param>
    public static string SaveFile(BitmapSource bitmap, string folder, byte[]? png = null, string? extension = null, int? quality = null, string? program = null)
    {
        extension ??= Extension;
        var data = extension == ".jpg" ? ImageFiles.Encode(bitmap, "captura.jpg", quality: quality ?? JpegQuality) : png ?? EncodePng(bitmap);
        Directory.CreateDirectory(folder);
        var name = NewName(program);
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
