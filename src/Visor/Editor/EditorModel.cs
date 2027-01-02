using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;

namespace Visor.Editor;

internal enum EditorTool
{
    Select,
    Arrow, // também a linha (L): é um estilo da seta na barra
    Rectangle,
    Ellipse,
    Pen,
    Text,
    Highlight,
    Pixelate, // esconder: tarja, pixelização ou desfoque, escolhido na barra (HideMode)
    Erase,
    Counter,
    Spotlight,
    Crop,
    Magnifier,
    Ruler, // a distância entre dois cliques (MeasureAnnotation); a da tela congelada é a Selection\Ruler
    Pointer, // o ponteiro do mouse: uma seta desenhada (o da captura, de verdade, liga e desliga à parte)
}

/// <summary>Pontas da ferramenta de seta: uma, duas ou nenhuma (linha).</summary>
internal enum ArrowEnds
{
    One,
    Both,
    Line,
}

/// <summary>Como a ferramenta Esconder cobre os dados.</summary>
internal enum HideMode
{
    /// <summary>Tarja de uma cor só: nada do original fica na imagem (o padrão).</summary>
    Solid,
    Pixelate,
    Blur,
}

/// <summary>Cores e tamanhos do editor. As cores seguem as teclas 1 a 6 (a 7ª é a própria); os tamanhos, P/M/G.</summary>
internal static class EditorPalette
{
    public static readonly Color[] Swatches =
    [
        Color.FromRgb(0xE5, 0x39, 0x35), // vermelho
        Color.FromRgb(0xFD, 0xD8, 0x35), // amarelo
        Color.FromRgb(0x43, 0xA0, 0x47), // verde
        Color.FromRgb(0x1E, 0x88, 0xE5), // azul
        Color.FromRgb(0x21, 0x21, 0x21), // preto
        Color.FromRgb(0xFF, 0xFF, 0xFF), // branco
    ];

    /// <summary>As do painel "mais cores" da 7ª cor.</summary>
    public static readonly Color[] More =
    [
        Color.FromRgb(0xFB, 0x8C, 0x00), Color.FromRgb(0xF4, 0x51, 0x1E), Color.FromRgb(0xB7, 0x1C, 0x1C),
        Color.FromRgb(0xD8, 0x1B, 0x60), Color.FromRgb(0x8E, 0x24, 0xAA), Color.FromRgb(0x5E, 0x35, 0xB1),
        Color.FromRgb(0x39, 0x49, 0xAB), Color.FromRgb(0x0D, 0x47, 0xA1), Color.FromRgb(0x03, 0x9B, 0xE5),
        Color.FromRgb(0x00, 0xAC, 0xC1), Color.FromRgb(0x00, 0x89, 0x7B), Color.FromRgb(0x7C, 0xB3, 0x42),
        Color.FromRgb(0xC0, 0xCA, 0x33), Color.FromRgb(0xFF, 0xB3, 0x00), Color.FromRgb(0x6D, 0x4C, 0x41),
        Color.FromRgb(0x75, 0x75, 0x75), Color.FromRgb(0x54, 0x6E, 0x7A), Color.FromRgb(0xBD, 0xBD, 0xBD),
    ];

    public static readonly double[] Stroke = [3, 5, 8];
    public static readonly double[] TextSize = [18, 26, 38];
    public static readonly int[] Block = [8, 12, 20];
    public static readonly int[] BlurRadius = [4, 8, 14];
    public static readonly double[] CounterRadius = [11, 15, 21];
}

/// <summary>
/// Os pixels da imagem base (BGRA), para a pixelização e para conferir resultados. Imutável:
/// girar, espelhar e redimensionar criam outra (o documento guarda a anterior para o desfazer).
/// </summary>
internal sealed class ImagePixels
{
    private readonly Lazy<BitmapSource> _bitmap;

    private ImagePixels(Lazy<BitmapSource> bitmap, byte[] bgra, int width, int height, bool hasAlpha)
    {
        _bitmap = bitmap;
        Bgra = bgra;
        Width = width;
        Height = height;
        HasAlpha = hasAlpha;
    }

    /// <summary>
    /// A imagem para o WPF desenhar. Feita só quando alguém pede (é outra cópia dos pixels): os quadros de um GIF
    /// que só passam por uma conta (girar, ajustar, gravar) nunca precisam dela.
    /// </summary>
    public BitmapSource Bitmap => _bitmap.Value;

    public byte[] Bgra { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Tem pixels transparentes (PNG recortado, ícone). Capturas de tela nunca têm.</summary>
    public bool HasAlpha { get; }

    public PixelRect Full => new(0, 0, Width, Height);

    public static ImagePixels From(BitmapSource bitmap)
    {
        var source = bitmap.Format == PixelFormats.Bgra32 || bitmap.Format == PixelFormats.Bgr32
            ? bitmap
            : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight;
        var bgra = new byte[width * height * 4];
        source.CopyPixels(bgra, width * 4, 0);
        // No Bgr32 o 4º byte é lixo (nas capturas costuma ser 0): só formatos com alfa contam.
        var hasAlpha = CanBeTransparent(bitmap) && AnyTransparent(bgra);
        return new ImagePixels(new Lazy<BitmapSource>(bitmap), bgra, width, height, hasAlpha);
    }

    /// <summary>Pixels BGRA já prontos (depois de girar, espelhar ou redimensionar).</summary>
    public static ImagePixels FromBgra(byte[] bgra, int width, int height, bool hasAlpha) =>
        new(new Lazy<BitmapSource>(() =>
        {
            var bitmap = BitmapSource.Create(width, height, 96, 96, hasAlpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, bgra, width * 4);
            bitmap.Freeze();
            return bitmap;
        }), bgra, width, height, hasAlpha);

    /// <summary>Gira 90° (no sentido do relógio ou ao contrário).</summary>
    public ImagePixels Rotate(bool clockwise)
    {
        int w = Width, h = Height;
        var output = new byte[Bgra.Length];
        var source = MemoryMarshal.Cast<byte, uint>(Bgra.AsSpan());
        var target = MemoryMarshal.Cast<byte, uint>(output.AsSpan());
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
                target[clockwise ? x * h + (h - 1 - y) : (w - 1 - x) * h + y] = source[y * w + x];
        }
        return FromBgra(output, h, w, HasAlpha);
    }

    public ImagePixels Flip(bool horizontal)
    {
        int w = Width, h = Height;
        var output = new byte[Bgra.Length];
        var source = MemoryMarshal.Cast<byte, uint>(Bgra.AsSpan());
        var target = MemoryMarshal.Cast<byte, uint>(output.AsSpan());
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
                target[horizontal ? y * w + (w - 1 - x) : (h - 1 - y) * w + x] = source[y * w + x];
        }
        return FromBgra(output, w, h, HasAlpha);
    }

    /// <summary>Só a parte <paramref name="area"/> (já dentro da imagem), como outra imagem.</summary>
    public ImagePixels Crop(PixelRect area)
    {
        var stride = area.Width * 4;
        var bgra = new byte[stride * area.Height];
        for (var y = 0; y < area.Height; y++)
            Buffer.BlockCopy(Bgra, ((area.Y + y) * Width + area.X) * 4, bgra, y * stride, stride);
        return FromBgra(bgra, area.Width, area.Height, HasAlpha);
    }

    /// <summary>Reamostra para o tamanho dado (suavizado, como no editor com zoom menor que 100%).</summary>
    public ImagePixels Resize(int width, int height)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
            dc.DrawImage(Bitmap, new Rect(0, 0, width, height));
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var bgra = new byte[width * height * 4];
        new FormatConvertedBitmap(target, PixelFormats.Bgra32, null, 0).CopyPixels(bgra, width * 4, 0);
        return FromBgra(bgra, width, height, HasAlpha);
    }

    /// <summary>O formato tem alfa (ou a paleta tem uma cor transparente): pode haver pixels transparentes.</summary>
    internal static bool CanBeTransparent(BitmapSource bitmap)
    {
        var format = bitmap.Format;
        if (format == PixelFormats.Bgra32 || format == PixelFormats.Pbgra32 || format == PixelFormats.Rgba64
            || format == PixelFormats.Prgba64 || format == PixelFormats.Rgba128Float || format == PixelFormats.Prgba128Float)
            return true;
        // PNG e GIF com paleta: a transparência fica na paleta.
        return bitmap.Palette?.Colors.Any(c => c.A < 255) == true;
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

    /// <summary>Retângulo em pixels inteiros que cobre <paramref name="rect"/>, cortado à imagem.</summary>
    public PixelRect Clamp(Rect rect) =>
        PixelRect.FromEdges((int)Math.Floor(rect.Left), (int)Math.Floor(rect.Top), (int)Math.Ceiling(rect.Right), (int)Math.Ceiling(rect.Bottom))
            .Intersect(Full);

    public BitmapSource Pixelate(PixelRect region, int block, bool textOnly = false) =>
        ToBitmap(Pixelator.Pixelate(Bgra, Width, region, block, textOnly ? Obscure.Foreground(Bgra, Width, region) : null), region);

    public BitmapSource Blur(PixelRect region, int radius, bool textOnly = false) =>
        ToBitmap(Obscure.Blur(Bgra, Width, Height, region, radius, textOnly, BlurredAll(radius)), region);

    // A imagem inteira desfocada, uma vez por raio: arrastar o desfoque só recorta dela (senão cada
    // movimento do mouse refazia a conta). Imagens enormes (rolagem longa) desfocam só em volta da região.
    private const long WholeBlurLimit = 16_000_000;
    private readonly Dictionary<int, byte[]> _blurred = [];

    private byte[]? BlurredAll(int radius)
    {
        if ((long)Width * Height > WholeBlurLimit)
            return null;
        radius = Math.Max(1, radius);
        lock (_blurred)
        {
            if (!_blurred.TryGetValue(radius, out var blurred))
                _blurred[radius] = blurred = Obscure.BlurAll(Bgra, Width, Full, radius);
            return blurred;
        }
    }

    public BitmapSource Erase(PixelRect region) => ToBitmap(Eraser.Fill(Bgra, Width, Height, region), region);

    /// <summary>A cor do pixel no ponto (pixels da imagem), ou null fora dela.</summary>
    public Color? ColorAt(Point point)
    {
        int x = (int)Math.Floor(point.X), y = (int)Math.Floor(point.Y);
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return null;
        var i = (y * Width + x) * 4;
        return Color.FromRgb(Bgra[i + 2], Bgra[i + 1], Bgra[i]);
    }

    /// <summary>A parte de <paramref name="area"/> sem as bordas de uma cor só; vazio se tudo é de uma cor.</summary>
    public PixelRect TrimBorders(PixelRect area) => AutoTrim.Find(Bgra, Width, area, HasAlpha);

    private static BitmapSource ToBitmap(byte[] pixels, PixelRect region)
    {
        var bitmap = BitmapSource.Create(region.Width, region.Height, 96, 96, PixelFormats.Bgra32, null, pixels, region.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}

internal static class Pixelator
{
    /// <summary>
    /// Cada bloco de <paramref name="block"/>×<paramref name="block"/> pixels vira a média dele (BGRA, opaco).
    /// Com <paramref name="only"/> (pixels da região que contam), os blocos sem nenhum deles ficam como eram.
    /// </summary>
    public static byte[] Pixelate(byte[] source, int sourceWidth, PixelRect region, int block, bool[]? only = null)
    {
        int width = region.Width, height = region.Height;
        var output = new byte[width * height * 4];
        for (var by = 0; by < height; by += block)
        {
            for (var bx = 0; bx < width; bx += block)
            {
                int bw = Math.Min(block, width - bx), bh = Math.Min(block, height - by);
                if (only is not null && !Any(only, width, bx, by, bw, bh))
                {
                    for (var y = by; y < by + bh; y++)
                    {
                        Buffer.BlockCopy(source, ((region.Y + y) * sourceWidth + region.X + bx) * 4, output, (y * width + bx) * 4, bw * 4);
                        for (var x = bx; x < bx + bw; x++)
                            output[(y * width + x) * 4 + 3] = 255;
                    }
                    continue;
                }
                long b = 0, g = 0, r = 0;
                for (var y = by; y < by + bh; y++)
                {
                    for (var x = bx; x < bx + bw; x++)
                    {
                        var i = ((region.Y + y) * sourceWidth + region.X + x) * 4;
                        b += source[i];
                        g += source[i + 1];
                        r += source[i + 2];
                    }
                }
                var n = bw * bh;
                for (var y = by; y < by + bh; y++)
                {
                    for (var x = bx; x < bx + bw; x++)
                    {
                        var o = (y * width + x) * 4;
                        output[o] = (byte)(b / n);
                        output[o + 1] = (byte)(g / n);
                        output[o + 2] = (byte)(r / n);
                        output[o + 3] = 255;
                    }
                }
            }
        }
        return output;
    }

    private static bool Any(bool[] mask, int width, int x0, int y0, int w, int h)
    {
        for (var y = y0; y < y0 + h; y++)
        {
            for (var x = x0; x < x0 + w; x++)
            {
                if (mask[y * width + x])
                    return true;
            }
        }
        return false;
    }
}

internal static class Geometry2D
{
    /// <summary>Ponto da curva de Bézier quadrática em <paramref name="t"/> (0 = início, 1 = fim).</summary>
    public static Point Bezier(Point p0, Point p1, Point p2, double t)
    {
        var u = 1 - t;
        return new Point(u * u * p0.X + 2 * u * t * p1.X + t * t * p2.X, u * u * p0.Y + 2 * u * t * p1.Y + t * t * p2.Y);
    }

    public static double DistanceToSegment(Point point, Point a, Point b)
    {
        var ab = b - a;
        var lengthSquared = ab.LengthSquared;
        if (lengthSquared == 0)
            return (point - a).Length;
        var t = Math.Clamp(Vector.Multiply(point - a, ab) / lengthSquared, 0, 1);
        return (point - (a + t * ab)).Length;
    }

    /// <summary>Shift em setas e linhas: ângulo no múltiplo de 45° mais próximo.</summary>
    public static Point SnapAngle(Point from, Point to)
    {
        var vector = to - from;
        if (vector.Length == 0)
            return to;
        var step = Math.PI / 4;
        var angle = Math.Round(Math.Atan2(vector.Y, vector.X) / step) * step;
        return from + new Vector(Math.Cos(angle), Math.Sin(angle)) * vector.Length;
    }

    /// <summary>
    /// O traço da caneta com menos pontos (Ramer–Douglas–Peucker): sai o que fica a menos de
    /// <paramref name="tolerance"/> da linha entre os vizinhos. Tira o tremido do mouse e deixa o arquivo leve.
    /// </summary>
    public static Point[] Simplify(IReadOnlyList<Point> points, double tolerance)
    {
        if (points.Count <= 2)
            return [.. points];
        var keep = new bool[points.Count];
        keep[0] = keep[^1] = true;
        var pending = new Stack<(int First, int Last)>();
        pending.Push((0, points.Count - 1));
        while (pending.Count > 0)
        {
            var (first, last) = pending.Pop();
            var farthest = -1;
            var distance = tolerance;
            for (var i = first + 1; i < last; i++)
            {
                var d = DistanceToSegment(points[i], points[first], points[last]);
                if (d > distance)
                {
                    farthest = i;
                    distance = d;
                }
            }
            if (farthest < 0)
                continue;
            keep[farthest] = true;
            pending.Push((first, farthest));
            pending.Push((farthest, last));
        }
        return [.. points.Where((_, i) => keep[i])];
    }

    /// <summary>Shift em retângulos, elipses e recorte: lados iguais, pelo maior.</summary>
    public static Point SnapSquare(Point from, Point to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        var side = Math.Max(Math.Abs(dx), Math.Abs(dy));
        return new Point(from.X + (dx < 0 ? -side : side), from.Y + (dy < 0 ? -side : side));
    }

    /// <summary>
    /// Recorte numa proporção fixa: largura ÷ altura = <paramref name="ratio"/> quando o arrasto é
    /// mais largo que alto, e o inverso (em pé) quando é mais alto. Em pixels inteiros, a partir de
    /// <paramref name="from"/> e sem sair de <paramref name="bounds"/>.
    /// </summary>
    public static Rect RatioRect(Point from, Point to, double ratio, Rect bounds)
    {
        from = new Point(Math.Clamp(Math.Round(from.X), bounds.Left, bounds.Right), Math.Clamp(Math.Round(from.Y), bounds.Top, bounds.Bottom));
        double dx = to.X - from.X, dy = to.Y - from.Y;
        var r = Math.Abs(dx) >= Math.Abs(dy) ? ratio : 1 / ratio;
        var roomX = dx < 0 ? from.X - bounds.Left : bounds.Right - from.X;
        var roomY = dy < 0 ? from.Y - bounds.Top : bounds.Bottom - from.Y;
        var width = Math.Floor(Math.Min(Math.Max(Math.Abs(dx), Math.Abs(dy) * r), Math.Min(roomX, roomY * r)));
        var height = Math.Min(Math.Round(width / r), Math.Floor(roomY));
        return new Rect(dx < 0 ? from.X - width : from.X, dy < 0 ? from.Y - height : from.Y, width, height);
    }
}

/// <summary>
/// "Aparar bordas": encolhe a área enquanto a linha (ou coluna) da beirada for toda da cor da
/// quina, com uma folga para o ruído do JPEG. Margens de prints e faixas pretas de vídeo somem.
/// </summary>
internal static class AutoTrim
{
    private const int Tolerance = 16;

    /// <param name="hasAlpha">Só imagens com transparência comparam o alfa (no Bgr32 o 4º byte é lixo).</param>
    public static PixelRect Find(byte[] bgra, int width, PixelRect area, bool hasAlpha)
    {
        int left = area.X, top = area.Y, right = area.Right, bottom = area.Bottom;
        var color = Index(width, left, top);
        while (top < bottom && Row(bgra, width, top, left, right, color, hasAlpha))
            top++;
        color = Index(width, left, bottom - 1);
        while (bottom > top && Row(bgra, width, bottom - 1, left, right, color, hasAlpha))
            bottom--;
        if (top == bottom)
            return default; // a imagem inteira é de uma cor só
        color = Index(width, left, top);
        while (left < right && Column(bgra, width, left, top, bottom, color, hasAlpha))
            left++;
        color = Index(width, right - 1, top);
        while (right > left && Column(bgra, width, right - 1, top, bottom, color, hasAlpha))
            right--;
        return PixelRect.FromEdges(left, top, right, bottom);
    }

    private static int Index(int width, int x, int y) => (y * width + x) * 4;

    private static bool Row(byte[] bgra, int width, int y, int left, int right, int color, bool hasAlpha)
    {
        for (var x = left; x < right; x++)
        {
            if (!Same(bgra, Index(width, x, y), color, hasAlpha))
                return false;
        }
        return true;
    }

    private static bool Column(byte[] bgra, int width, int x, int top, int bottom, int color, bool hasAlpha)
    {
        for (var y = top; y < bottom; y++)
        {
            if (!Same(bgra, Index(width, x, y), color, hasAlpha))
                return false;
        }
        return true;
    }

    private static bool Same(byte[] bgra, int i, int color, bool hasAlpha)
    {
        if (hasAlpha && bgra[i + 3] == 0 && bgra[color + 3] == 0)
            return true; // transparente é transparente, seja qual for a cor por baixo
        for (var c = 0; c < (hasAlpha ? 4 : 3); c++)
        {
            if (Math.Abs(bgra[i + c] - bgra[color + c]) > Tolerance)
                return false;
        }
        return true;
    }
}
