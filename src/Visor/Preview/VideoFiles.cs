using System.Windows.Media.Imaging;
using Visor.Editor;
using Visor.Infrastructure;

namespace Visor.Preview;

/// <summary>Tamanho e duração de um vídeo, pelas propriedades do Windows (as mesmas da coluna "Duração" do Explorer).</summary>
internal readonly record struct VideoInfo(int Width, int Height, TimeSpan Duration);

/// <summary>Vídeos: quais extensões contam, o tamanho e a duração, e quanto dura um GIF.</summary>
internal static class VideoFiles
{
    /// <summary>Os formatos que o Windows costuma tocar (o MP4 é o que o Visor grava).</summary>
    public static readonly string[] Extensions = [".mp4", ".m4v", ".mov", ".webm", ".mkv", ".avi", ".wmv"];

    private static readonly HashSet<string> Known = new(Extensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsVideo(string path) => Known.Contains(Path.GetExtension(path));

    public static bool IsGif(string path) => Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tamanho e duração pelo sistema de propriedades do Windows; null se ele não souber ler o arquivo.</summary>
    public static async Task<VideoInfo?> InfoAsync(string path)
    {
        try
        {
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var properties = await file.Properties.GetVideoPropertiesAsync();
            return properties.Width == 0 && properties.Duration == TimeSpan.Zero
                ? null
                : new VideoInfo((int)properties.Width, (int)properties.Height, properties.Duration);
        }
        catch (Exception ex)
        {
            Log.Warn($"Não deu para ler as propriedades do vídeo {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Quadros e duração de um GIF, só pelos cabeçalhos (sem montar a imagem); null se não der para ler.</summary>
    public static (int Frames, TimeSpan Duration)? GifLength(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var count = decoder.Frames.Count;
            var total = TimeSpan.Zero;
            for (var i = 0; i < count; i++)
                total += GifAnimation.DelayOf(decoder.Frames[i]);
            return (count, total);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>"0:07", "1:05", "1:02:03".</summary>
    public static string Clock(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
}
