using System.Diagnostics;
using System.Windows.Media.Imaging;
using Captura.Infrastructure;

namespace Captura.Output;

/// <summary>Destinos de uma captura em arquivo. A área de transferência fica em <see cref="NativeClipboard"/>.</summary>
internal static class CaptureOutput
{
    public static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static string SaveFile(byte[] png, string folder)
    {
        Directory.CreateDirectory(folder);
        var name = $"Captura {DateTime.Now:yyyy-MM-dd HH.mm.ss}";
        var path = Path.Combine(folder, name + ".png");
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{name} ({i}).png");
        File.WriteAllBytes(path, png);
        return path;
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
