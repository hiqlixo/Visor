using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Infrastructure;

namespace Visor.Editor;

/// <summary>
/// Os quadros de um GIF animado já montados (cada um com o que os anteriores deixaram na tela) e quanto tempo cada
/// um fica. Imutável: apagar quadros, mudar o tempo, girar ou ajustar criam outra (o editor guarda as anteriores
/// para o desfazer, e os quadros que não mudaram são os mesmos nas duas).
/// <para>
/// Até <see cref="RawLimit"/>, os quadros ficam em BGRA cru; acima disso, comprimidos (Deflate, o mais rápido):
/// uma gravação de tela de 2560 × 1440 com 300 quadros teria 4,4 GB crus, e comprimida fica com algumas dezenas de
/// MB, porque quase tudo é igual de um quadro para o outro. <see cref="Frame"/> descomprime na hora (e guarda os
/// últimos pedidos).
/// </para>
/// </summary>
internal sealed class GifAnimation
{
    /// <summary>Até quanto (todos os quadros, em BGRA) os quadros ficam crus na memória.</summary>
    internal static long RawLimit { get; set; } = 384L * 1024 * 1024;

    /// <summary>Memória máxima dos quadros guardados (já comprimidos); GIFs maiores abrem parados, no primeiro quadro.</summary>
    private const long MaxStored = 1024L * 1024 * 1024;

    /// <summary>Quadros demais (o editor mostra uma miniatura de cada): abre parado.</summary>
    private const int MaxFrames = 20_000;

    private readonly byte[][] _data;
    private readonly object _cacheLock = new();
    private readonly LinkedList<(int Index, ImagePixels Pixels)> _cache = new();

    private GifAnimation(byte[][] data, TimeSpan[] delays, int width, int height, bool hasAlpha, bool packed)
    {
        _data = data;
        Delays = delays;
        Width = width;
        Height = height;
        HasAlpha = hasAlpha;
        Packed = packed;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Algum quadro tem pixels transparentes (vale para todos: o fundo xadrez e o PNG não mudam de um quadro para o outro).</summary>
    public bool HasAlpha { get; }

    /// <summary>Os quadros estão comprimidos na memória.</summary>
    public bool Packed { get; }

    public int Count => _data.Length;

    /// <summary>Quanto tempo cada quadro fica na tela.</summary>
    public TimeSpan[] Delays { get; }

    public TimeSpan Duration => TimeSpan.FromTicks(Delays.Sum(d => d.Ticks));

    /// <summary>O início de cada quadro desde o começo da animação.</summary>
    public TimeSpan Start(int index) => TimeSpan.FromTicks(Delays.Take(index).Sum(d => d.Ticks));

    /// <summary>Os pixels do quadro (os últimos pedidos ficam guardados, para tocar sem descomprimir de novo).</summary>
    public ImagePixels Frame(int index)
    {
        if ((uint)index >= (uint)_data.Length)
            throw new ArgumentOutOfRangeException(nameof(index));
        lock (_cacheLock)
        {
            for (var node = _cache.First; node is not null; node = node.Next)
            {
                if (node.Value.Index == index)
                {
                    _cache.Remove(node);
                    _cache.AddFirst(node);
                    return node.Value.Pixels;
                }
            }
        }
        var pixels = ImagePixels.FromBgra(Unpack(_data[index], Packed, Width * Height * 4), Width, Height, HasAlpha);
        lock (_cacheLock)
        {
            _cache.AddFirst((index, pixels));
            // Crus, os pixels já estão na memória e o que se guarda é só a imagem do WPF (outra cópia): poucos bastam.
            while (_cache.Count > (Packed ? 6 : 3))
                _cache.RemoveLast();
        }
        return pixels;
    }

    /// <summary>Os bytes BGRA do quadro, sem passar pela memória dos últimos pedidos (miniaturas, gravar o GIF).</summary>
    public byte[] Bgra(int index) => Unpack(_data[index], Packed, Width * Height * 4);

    /// <summary>
    /// O mesmo objeto enquanto o quadro não muda (apagar outros, mudar o tempo e inverter a ordem mantêm os
    /// quadros): serve de chave para guardar a miniatura.
    /// </summary>
    public object KeyOf(int index) => _data[index];

    /// <summary>A imagem do quadro, para mostrar.</summary>
    public BitmapSource Bitmap(int index) => Frame(index).Bitmap;

    /// <summary>Monta os quadros; null se o GIF tem um quadro só, é grande demais ou vem com dados estranhos.</summary>
    public static GifAnimation? TryCreate(BitmapDecoder decoder, string path, long? rawLimit = null)
    {
        var count = decoder.Frames.Count;
        if (count < 2)
            return null;
        if (count > MaxFrames)
        {
            Log.Info($"GIF com quadros demais para animar ({count}): {path}");
            return null;
        }
        try
        {
            var (width, height) = ScreenSize(decoder);
            var frameBytes = (long)width * height * 4;
            if (frameBytes > int.MaxValue / 2)
                return null;
            var packed = frameBytes * count > (rawLimit ?? RawLimit);
            var canvas = new byte[width * height * 4];
            var data = new byte[count][];
            var delays = new TimeSpan[count];
            var hasAlpha = false;
            long stored = 0;
            for (var i = 0; i < count; i++)
            {
                var frame = decoder.Frames[i];
                var info = Describe(frame);
                var before = info.Disposal == 3 ? (byte[])canvas.Clone() : null;
                Draw(canvas, width, height, frame, info);
                if (!hasAlpha)
                    hasAlpha = AnyTransparent(canvas);
                data[i] = packed ? Pack(canvas) : (byte[])canvas.Clone();
                stored += data[i].Length;
                if (stored > MaxStored)
                {
                    Log.Info($"GIF grande demais para animar ({width}x{height}, {count} quadros): {path}");
                    return null;
                }
                // Como os navegadores: atrasos de 0 ou 10 ms viram 100 ms.
                delays[i] = TimeSpan.FromMilliseconds(info.Delay <= 1 ? 100 : info.Delay * 10);
                // O que fazer com o quadro antes de desenhar o próximo: 2 apaga a área dele, 3 volta ao que era.
                if (info.Disposal == 2)
                    Clear(canvas, width, height, info);
                else if (before is not null)
                    canvas = before;
            }
            return new GifAnimation(data, delays, width, height, hasAlpha, packed);
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException or FileFormatException or OutOfMemoryException)
        {
            Log.Warn($"Não deu para montar a animação de {path}; abre parado ({ex.Message})");
            return null;
        }
    }

    /// <summary>Uma animação a partir de quadros prontos (todos do mesmo tamanho).</summary>
    public static GifAnimation FromFrames(IReadOnlyList<ImagePixels> frames, IReadOnlyList<TimeSpan> delays)
    {
        if (frames.Count == 0 || frames.Count != delays.Count)
            throw new ArgumentException("Cada quadro precisa do seu tempo", nameof(frames));
        int width = frames[0].Width, height = frames[0].Height;
        if (frames.Any(f => f.Width != width || f.Height != height))
            throw new ArgumentException("Os quadros precisam ter o mesmo tamanho", nameof(frames));
        var packed = (long)width * height * 4 * frames.Count > RawLimit;
        var data = new byte[frames.Count][];
        Parallel.For(0, frames.Count, i => data[i] = packed ? Pack(frames[i].Bgra) : frames[i].Bgra);
        return new GifAnimation(data, [.. delays], width, height, frames.Any(f => f.HasAlpha), packed);
    }

    /// <summary>
    /// Cada quadro passa por <paramref name="change"/> (girar, espelhar, ajustar, redimensionar, achatar); os tempos
    /// ficam. Cada resultado já vai para o formato guardado (comprimido, se for o caso) antes do próximo: os quadros
    /// prontos nunca ficam todos crus na memória ao mesmo tempo. <paramref name="parallel"/>: a conta não usa o WPF
    /// (só os bytes), e os quadros podem ir ao mesmo tempo.
    /// </summary>
    public GifAnimation Map(Func<int, ImagePixels, ImagePixels> change, bool parallel)
    {
        ImagePixels Source(int i) => ImagePixels.FromBgra(Bgra(i), Width, Height, HasAlpha);
        // O primeiro diz o tamanho (redimensionar muda), e com ele se decide se os quadros vão comprimidos;
        // comprimidos continuam comprimidos (quem decidiu, ao abrir, sabia da memória).
        var first = change(0, Source(0));
        int width = first.Width, height = first.Height;
        var packed = Packed || (long)width * height * 4 * Count > RawLimit;
        var data = new byte[Count][];
        var alpha = new bool[Count];
        void Keep(int i, ImagePixels result)
        {
            if (result.Width != width || result.Height != height)
                throw new InvalidOperationException("Os quadros mudaram para tamanhos diferentes");
            data[i] = packed ? Pack(result.Bgra) : result.Bgra;
            alpha[i] = result.HasAlpha;
        }
        Keep(0, first);
        if (parallel)
            Parallel.For(1, Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i => Keep(i, change(i, Source(i))));
        else
        {
            for (var i = 1; i < Count; i++)
                Keep(i, change(i, Source(i)));
        }
        return new GifAnimation(data, [.. Delays], width, height, alpha.Any(a => a), packed);
    }

    /// <summary>Sem os quadros de <paramref name="indices"/>; null se não sobrasse nenhum.</summary>
    public GifAnimation? Without(IReadOnlyCollection<int> indices)
    {
        var keep = Enumerable.Range(0, Count).Where(i => !indices.Contains(i)).ToArray();
        if (keep.Length == 0)
            return null;
        return new GifAnimation([.. keep.Select(i => _data[i])], [.. keep.Select(i => Delays[i])], Width, Height, HasAlpha, Packed);
    }

    /// <summary>Os mesmos quadros com outros tempos.</summary>
    public GifAnimation WithDelays(IReadOnlyList<TimeSpan> delays)
    {
        if (delays.Count != Count)
            throw new ArgumentException("Um tempo por quadro", nameof(delays));
        return new GifAnimation(_data, [.. delays], Width, Height, HasAlpha, Packed);
    }

    /// <summary>Os quadros de trás para a frente.</summary>
    public GifAnimation Reversed() =>
        new([.. _data.Reverse()], [.. Delays.Reverse()], Width, Height, HasAlpha, Packed);

    /// <summary>O quadro <paramref name="index"/> mais uma vez, logo depois dele (com o mesmo tempo).</summary>
    public GifAnimation Duplicated(int index)
    {
        var data = _data.ToList();
        var delays = Delays.ToList();
        data.Insert(index + 1, _data[index]);
        delays.Insert(index + 1, Delays[index]);
        return new GifAnimation([.. data], [.. delays], Width, Height, HasAlpha, Packed);
    }

    private static byte[] Pack(byte[] bgra)
    {
        using var output = new MemoryStream(bgra.Length / 16 + 64);
        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
            deflate.Write(bgra);
        return output.ToArray();
    }

    private static byte[] Unpack(byte[] data, bool packed, int length)
    {
        if (!packed)
            return data; // o ImagePixels nunca muda os bytes: dá para dividir o mesmo vetor
        var bgra = new byte[length];
        using var deflate = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress);
        deflate.ReadExactly(bgra);
        return bgra;
    }

    private static bool AnyTransparent(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
        {
            if (bgra[i] < 255)
                return true;
        }
        return false;
    }

    /// <summary>Quanto tempo o quadro fica na tela (atrasos de 0 ou 10 ms viram 100 ms, como nos navegadores).</summary>
    public static TimeSpan DelayOf(BitmapFrame frame)
    {
        var delay = Number(Read(() => frame.Metadata as BitmapMetadata), "/grctlext/Delay") ?? 0;
        return TimeSpan.FromMilliseconds(delay <= 1 ? 100 : delay * 10);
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
