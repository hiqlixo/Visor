using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Infrastructure;

namespace Captura.Editor;

/// <summary>
/// Os quadros de um GIF animado já montados (cada um com o que os anteriores deixaram na tela) e
/// quanto tempo cada um fica. Só para mostrar: editar vale para o primeiro quadro.
/// </summary>
internal sealed record GifAnimation(BitmapSource[] Frames, TimeSpan[] Delays)
{
    /// <summary>Memória máxima dos quadros montados; GIFs maiores abrem parados, no primeiro quadro.</summary>
    private const long MaxBytes = 400L * 1024 * 1024;

    /// <summary>Monta os quadros; null se o GIF tem um quadro só, é grande demais ou vem com dados estranhos.</summary>
    public static GifAnimation? TryCreate(BitmapDecoder decoder, string path)
    {
        var count = decoder.Frames.Count;
        if (count < 2)
            return null;
        try
        {
            var (width, height) = ScreenSize(decoder);
            if ((long)width * height * 4 * count > MaxBytes)
            {
                Log.Info($"GIF grande demais para animar ({width}x{height}, {count} quadros): {path}");
                return null;
            }
            var canvas = new byte[width * height * 4];
            var frames = new BitmapSource[count];
            var delays = new TimeSpan[count];
            for (var i = 0; i < count; i++)
            {
                var frame = decoder.Frames[i];
                var info = Describe(frame);
                var before = info.Disposal == 3 ? (byte[])canvas.Clone() : null;
                Draw(canvas, width, height, frame, info);
                var snapshot = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, canvas, width * 4);
                snapshot.Freeze();
                frames[i] = snapshot;
                // Como os navegadores: atrasos de 0 ou 10 ms viram 100 ms.
                delays[i] = TimeSpan.FromMilliseconds(info.Delay <= 1 ? 100 : info.Delay * 10);
                // O que fazer com o quadro antes de desenhar o próximo: 2 apaga a área dele, 3 volta ao que era.
                if (info.Disposal == 2)
                    Clear(canvas, width, height, info);
                else if (before is not null)
                    canvas = before;
            }
            return new GifAnimation(frames, delays);
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException or FileFormatException)
        {
            Log.Warn($"Não deu para montar a animação de {path}; abre parado ({ex.Message})");
            return null;
        }
    }

    private readonly record struct FrameInfo(int Left, int Top, int Width, int Height, int Delay, int Disposal);

    /// <summary>Tamanho da "tela" do GIF; os quadros podem ser menores e ficar em qualquer ponto dela.</summary>
    private static (int Width, int Height) ScreenSize(BitmapDecoder decoder)
    {
        var first = decoder.Frames[0];
        var metadata = Read(() => decoder.Metadata);
        return (Number(metadata, "/logscrdesc/Width") ?? first.PixelWidth, Number(metadata, "/logscrdesc/Height") ?? first.PixelHeight);
    }

    private static FrameInfo Describe(BitmapFrame frame)
    {
        var metadata = Read(() => frame.Metadata as BitmapMetadata);
        return new FrameInfo(
            Number(metadata, "/imgdesc/Left") ?? 0,
            Number(metadata, "/imgdesc/Top") ?? 0,
            frame.PixelWidth,
            frame.PixelHeight,
            Number(metadata, "/grctlext/Delay") ?? 0,
            Number(metadata, "/grctlext/Disposal") ?? 0);
    }

    /// <summary>Copia os pixels não transparentes do quadro para a tela (no GIF, ou é transparente ou não é).</summary>
    private static void Draw(byte[] canvas, int width, int height, BitmapSource frame, FrameInfo info)
    {
        var pixels = new byte[info.Width * info.Height * 4];
        new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, info.Width * 4, 0);
        for (var y = 0; y < info.Height; y++)
        {
            var ty = info.Top + y;
            if (ty < 0 || ty >= height)
                continue;
            for (var x = 0; x < info.Width; x++)
            {
                var tx = info.Left + x;
                var source = (y * info.Width + x) * 4;
                if (tx < 0 || tx >= width || pixels[source + 3] == 0)
                    continue;
                Buffer.BlockCopy(pixels, source, canvas, (ty * width + tx) * 4, 4);
            }
        }
    }

    private static void Clear(byte[] canvas, int width, int height, FrameInfo info)
    {
        for (var y = Math.Max(0, info.Top); y < Math.Min(height, info.Top + info.Height); y++)
        {
            var left = Math.Max(0, info.Left);
            var right = Math.Min(width, info.Left + info.Width);
            if (right > left)
                Array.Clear(canvas, (y * width + left) * 4, (right - left) * 4);
        }
    }

    private static BitmapMetadata? Read(Func<BitmapMetadata?> get)
    {
        try
        {
            return get();
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static int? Number(BitmapMetadata? metadata, string query)
    {
        try
        {
            return metadata?.GetQuery(query) is { } value and (byte or ushort or short or uint or int) ? Convert.ToInt32(value) : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            return null;
        }
    }
}
