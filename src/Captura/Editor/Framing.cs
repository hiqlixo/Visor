using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;

namespace Captura.Editor;

/// <summary>Moldura escolhida no editor.</summary>
/// <param name="Background">Índice em <see cref="Framing.Backgrounds"/>.</param>
/// <param name="Margin">Margem: 0 pequena, 1 média, 2 grande.</param>
/// <param name="Corners">Cantos da imagem: 0 retos, 1 suaves, 2 redondos.</param>
/// <param name="Shadow">Sombra: 0 sem, 1 suave, 2 forte.</param>
/// <param name="Ratio">Proporção da imagem final: 0 livre, 1 quadrada, 2 4:3, 3 16:9 (em pé, vira 3:4 e 9:16).</param>
internal sealed record FrameStyle(int Background = 0, int Margin = 1, int Corners = 1, int Shadow = 1, int Ratio = 0);

internal enum BackdropKind
{
    Gradient,
    Solid,
    Blur, // a própria imagem, desfocada e ampliada
}

/// <summary>
/// Moldura "bonita": fundo (degradê, cor lisa ou a própria imagem desfocada) com margem, sombra
/// desfocada de verdade e cantos arredondados em volta da captura. O editor e a exportação desenham
/// pelo mesmo código, então o que se vê é o que sai.
/// </summary>
internal static class Framing
{
    public static readonly (string Name, BackdropKind Kind, Color From, Color To)[] Backgrounds =
    [
        ("Azul e roxo", BackdropKind.Gradient, Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x8B, 0x5C, 0xF6)),
        ("Pôr do sol", BackdropKind.Gradient, Color.FromRgb(0xF9, 0x73, 0x16), Color.FromRgb(0xEC, 0x48, 0x99)),
        ("Menta", BackdropKind.Gradient, Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0x06, 0xB6, 0xD4)),
        ("Grafite", BackdropKind.Gradient, Color.FromRgb(0x47, 0x55, 0x69), Color.FromRgb(0x0F, 0x17, 0x2A)),
        ("Claro", BackdropKind.Gradient, Color.FromRgb(0xE2, 0xE8, 0xF0), Color.FromRgb(0xF8, 0xFA, 0xFC)),
        ("Oceano", BackdropKind.Gradient, Color.FromRgb(0x0E, 0xA5, 0xE9), Color.FromRgb(0x1E, 0x40, 0xAF)),
        ("Pêssego", BackdropKind.Gradient, Color.FromRgb(0xFD, 0xBA, 0x74), Color.FromRgb(0xF9, 0xA8, 0xD4)),
        ("Lavanda", BackdropKind.Gradient, Color.FromRgb(0xA7, 0x8B, 0xFA), Color.FromRgb(0x67, 0xE8, 0xF9)),
        ("Branco", BackdropKind.Solid, Colors.White, Colors.White),
        ("Cinza", BackdropKind.Solid, Color.FromRgb(0xE5, 0xE7, 0xEB), Color.FromRgb(0xE5, 0xE7, 0xEB)),
        ("Preto", BackdropKind.Solid, Color.FromRgb(0x11, 0x11, 0x11), Color.FromRgb(0x11, 0x11, 0x11)),
        ("Da imagem", BackdropKind.Blur, Colors.Gray, Colors.Gray),
    ];

    public static readonly string[] MarginNames = ["Pequena", "Média", "Grande"];
    public static readonly string[] CornerNames = ["Retos", "Suaves", "Redondos"];
    public static readonly string[] ShadowNames = ["Sem", "Suave", "Forte"];
    public static readonly string[] RatioNames = ["Livre", "1:1", "4:3", "16:9"];
    private static readonly double?[] Ratios = [null, 1, 4 / 3.0, 16 / 9.0];

    /// <summary>Maior imagem final com proporção fixa (o mesmo limite do redimensionar).</summary>
    private const double MaxRatioPixels = 150_000_000;

    private static readonly Dictionary<(int, int, int, int), BitmapSource> Shadows = [];

    /// <summary>O fundo "Da imagem" de cada imagem, enquanto ela existe: sem prender a captura na memória depois que o editor fecha.</summary>
    private static readonly ConditionalWeakTable<ImagePixels, Tuple<PixelRect, BitmapSource>> Blurred = new();

    /// <summary>Margem em volta da imagem: uma fração do lado maior, com mínimo e máximo por tamanho.</summary>
    public static int Padding(FrameStyle frame, PixelRect crop)
    {
        var (share, min, max) = Math.Clamp(frame.Margin, 0, 2) switch
        {
            0 => (0.035, 16, 56),
            1 => (0.06, 32, 96),
            _ => (0.10, 48, 160),
        };
        return (int)Math.Round(Math.Clamp(Math.Max(crop.Width, crop.Height) * share, min, max));
    }

    /// <summary>
    /// Distância do canto da moldura até a imagem, na horizontal e na vertical: a margem, mais o
    /// que falta para a imagem final ter a proporção escolhida (a imagem fica no meio).
    /// </summary>
    public static (int X, int Y) Inset(FrameStyle frame, PixelRect crop)
    {
        var pad = Padding(frame, crop);
        double width = crop.Width + 2 * pad, height = crop.Height + 2 * pad;
        if (Ratios[Math.Clamp(frame.Ratio, 0, Ratios.Length - 1)] is double ratio)
        {
            if (crop.Height > crop.Width)
                ratio = 1 / ratio; // imagem em pé: 4:3 vira 3:4
            var (w, h) = width / height < ratio ? (height * ratio, height) : (width, width / ratio);
            // Numa captura com rolagem longa, 1:1 daria 30.000 × 30.000 px (quase tudo fundo), grande
            // demais para gerar (o tamanho em bytes nem cabe num int): aí a proporção fica de fora.
            if (w * h <= MaxRatioPixels)
                (width, height) = (w, h);
        }
        return ((int)Math.Round((width - crop.Width) / 2), (int)Math.Round((height - crop.Height) / 2));
    }

    /// <summary>
    /// Raio dos cantos da imagem: proporcional ao tamanho, para não sumir em prints grandes, e nunca
    /// mais que metade do lado menor (uma faixa fina, como a barra de favoritos, vira uma pílula).
    /// </summary>
    public static double CornerRadius(FrameStyle frame, PixelRect crop)
    {
        var side = Math.Max(crop.Width, crop.Height);
        var radius = Math.Clamp(frame.Corners, 0, 2) switch
        {
            0 => 0,
            1 => Math.Clamp(side * 0.008, 8, 18),
            _ => Math.Clamp(side * 0.018, 16, 40),
        };
        return Math.Min(radius, Math.Min(crop.Width, crop.Height) / 2.0);
    }

    /// <summary>Fundo e sombra. A imagem vai em <paramref name="image"/>, recortada por <see cref="ImageClip"/>.</summary>
    /// <param name="crop">O recorte, para o fundo "Da imagem".</param>
    /// <param name="canvas">A tela, quando é maior que o recorte (anotações fora da imagem): a sombra vai em volta dela.</param>
    public static void DrawBackdrop(DrawingContext dc, FrameStyle frame, Rect outer, Rect image, ImagePixels pixels, PixelRect crop, PixelRect? canvas = null)
    {
        var (_, kind, from, to) = Backgrounds[Math.Clamp(frame.Background, 0, Backgrounds.Length - 1)];
        switch (kind)
        {
            case BackdropKind.Blur:
                DrawBlurred(dc, outer, pixels, crop);
                break;
            case BackdropKind.Solid:
                dc.DrawRectangle(Frozen(new SolidColorBrush(from)), null, outer);
                break;
            default:
                dc.DrawRectangle(Frozen(new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1))), null, outer);
                break;
        }
        if (frame.Shadow > 0)
            DrawShadow(dc, frame, image, canvas ?? crop, pixels.HasAlpha);
    }

    public static Geometry ImageClip(FrameStyle frame, Rect image, PixelRect crop)
    {
        var radius = CornerRadius(frame, crop);
        var clip = new RectangleGeometry(image, radius, radius);
        clip.Freeze();
        return clip;
    }

    /// <summary>Amostra do fundo para os botões do painel.</summary>
    public static Brush Swatch(int background)
    {
        var (_, kind, from, to) = Backgrounds[background];
        return kind == BackdropKind.Blur
            ? Frozen(new LinearGradientBrush([new GradientStop(Color.FromRgb(0x9C, 0xA3, 0xAF), 0), new GradientStop(Color.FromRgb(0xD1, 0xD5, 0xDB), 0.5), new GradientStop(Color.FromRgb(0x6B, 0x72, 0x80), 1)], 45))
            : Frozen(new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1)));
    }

    /// <summary>
    /// Sombra desfocada de verdade: a forma da imagem pintada num bitmap pequeno (¼ do tamanho, e
    /// nunca mais que ~512 px), desfocada (três passadas de média, quase uma gaussiana) e ampliada por
    /// baixo da imagem. Um bitmap sai igual na tela e no arquivo, ao contrário dos efeitos do WPF.
    /// </summary>
    /// <param name="transparent">Imagem com partes transparentes: a sombra não aparece por trás delas, só em volta.</param>
    private static void DrawShadow(DrawingContext dc, FrameStyle frame, Rect image, PixelRect crop, bool transparent)
    {
        var side = Math.Max(crop.Width, crop.Height);
        var strong = frame.Shadow >= 2;
        var blur = strong ? Math.Clamp(side * 0.03, 12, 56) : Math.Clamp(side * 0.02, 8, 36);
        var drop = blur * (strong ? 0.45 : 0.35);
        var radius = CornerRadius(frame, crop);
        var bitmap = ShadowBitmap((int)Math.Round(image.Width), (int)Math.Round(image.Height), (int)Math.Round(radius), (int)Math.Round(blur), strong ? 0.5 : 0.3);
        var spread = blur * 1.5;
        var area = new Rect(image.X - spread, image.Y - spread + drop, image.Width + 2 * spread, image.Height + 2 * spread);
        if (transparent)
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(area), new RectangleGeometry(image, radius, radius)));
        DrawSmooth(dc, bitmap, area);
        if (transparent)
            dc.Pop();
    }

    /// <summary>
    /// Bitmap ampliado sempre suavizado: o editor desenha a captura pixel a pixel com zoom acima de
    /// 100%, e sombra e fundo desfocado ficariam quadriculados.
    /// </summary>
    private static void DrawSmooth(DrawingContext dc, BitmapSource bitmap, Rect rect)
    {
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.Linear);
        using (var inner = group.Open())
            inner.DrawImage(bitmap, rect);
        dc.DrawDrawing(group);
    }

    private static BitmapSource ShadowBitmap(int width, int height, int radius, int blur, double opacity)
    {
        var key = (width, height, radius, blur * (opacity > 0.4 ? -1 : 1));
        lock (Shadows)
        {
            if (Shadows.TryGetValue(key, out var cached))
                return cached;
        }
        var spread = blur * 1.5;
        // ¼ do tamanho basta para uma sombra desfocada; numa captura de rolagem de 20.000 px, até ¼
        // daria um bitmap enorme (e seis cópias dele no desfoque), então o lado maior fica em ~512 px.
        var scale = Math.Min(0.25, 512.0 / Math.Max(width + 2 * spread, height + 2 * spread));
        var w = Math.Max(4, (int)Math.Ceiling((width + 2 * spread) * scale));
        var h = Math.Max(4, (int)Math.Ceiling((height + 2 * spread) * scale));
        var mask = new double[w * h];
        double left = spread * scale, top = spread * scale, right = left + width * scale, bottom = top + height * scale;
        // O raio arredondado pode passar da metade do lado menor; o Math.Clamp abaixo lançaria exceção.
        var r = Math.Min(radius * scale, Math.Min(right - left, bottom - top) / 2);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                if (px < left || px > right || py < top || py > bottom)
                    continue;
                // Nos cantos, só dentro do círculo do arredondado.
                var cx = Math.Max(left + r, Math.Min(px, right - r));
                var cy = Math.Max(top + r, Math.Min(py, bottom - r));
                if ((px - cx) * (px - cx) + (py - cy) * (py - cy) <= r * r)
                    mask[y * w + x] = 1;
            }
        }
        var radiusPx = Math.Max(1, (int)Math.Round(blur * scale / 2));
        var spare = new double[mask.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            BoxBlur(mask, spare, w, h, radiusPx, horizontal: true);
            BoxBlur(spare, mask, w, h, radiusPx, horizontal: false);
        }
        var pixels = new byte[w * h * 4];
        for (var i = 0; i < mask.Length; i++)
            pixels[i * 4 + 3] = (byte)Math.Round(Math.Clamp(mask[i] * opacity, 0, 1) * 255); // preto pré-multiplicado: só o alfa
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        bitmap.Freeze();
        lock (Shadows)
        {
            if (Shadows.Count > 16)
                Shadows.Clear();
            Shadows[key] = bitmap;
        }
        return bitmap;
    }

    private static double[] BoxBlur(double[] source, int w, int h, int radius, bool horizontal) =>
        BoxBlur(source, new double[source.Length], w, h, radius, horizontal);

    /// <summary>Média deslizante numa direção, gravando em <paramref name="output"/> (para reaproveitar o buffer).</summary>
    private static double[] BoxBlur(double[] source, double[] output, int w, int h, int radius, bool horizontal)
    {
        var (outer, inner) = horizontal ? (h, w) : (w, h);
        var window = 2 * radius + 1;
        for (var o = 0; o < outer; o++)
        {
            int Index(int i) => horizontal ? o * w + i : i * w + o;
            double sum = 0;
            for (var i = -radius; i <= radius; i++)
                sum += source[Index(Math.Clamp(i, 0, inner - 1))];
            for (var i = 0; i < inner; i++)
            {
                output[Index(i)] = sum / window;
                sum += source[Index(Math.Min(i + radius + 1, inner - 1))] - source[Index(Math.Max(i - radius, 0))];
            }
        }
        return output;
    }

    /// <summary>
    /// Fundo "Da imagem": a própria captura reduzida a ~48 px, desfocada e ampliada para cobrir a
    /// moldura toda, um pouco escurecida para a imagem de cima se destacar.
    /// </summary>
    private static void DrawBlurred(DrawingContext dc, Rect outer, ImagePixels pixels, PixelRect crop)
    {
        var blur = BlurredCopy(pixels, crop);
        // Cobre a moldura inteira mantendo a proporção (o que sobra fica de fora).
        var scale = Math.Max(outer.Width / blur.PixelWidth, outer.Height / blur.PixelHeight);
        var width = blur.PixelWidth * scale;
        var height = blur.PixelHeight * scale;
        dc.PushClip(new RectangleGeometry(outer));
        DrawSmooth(dc, blur, new Rect(outer.X + (outer.Width - width) / 2, outer.Y + (outer.Height - height) / 2, width, height));
        dc.DrawRectangle(Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0, 0, 0))), null, outer);
        dc.Pop();
    }

    private static BitmapSource BlurredCopy(ImagePixels pixels, PixelRect crop)
    {
        if (Blurred.TryGetValue(pixels, out var cached) && cached.Item1 == crop)
            return cached.Item2;
        const int target = 48;
        var scale = (double)target / Math.Max(crop.Width, crop.Height);
        int w = Math.Max(2, (int)Math.Round(crop.Width * scale)), h = Math.Max(2, (int)Math.Round(crop.Height * scale));
        var channels = new double[3][];
        for (var c = 0; c < 3; c++)
            channels[c] = new double[w * h];
        // Média de cada bloco da imagem (redução sem serrilhado).
        for (var y = 0; y < h; y++)
        {
            int y0 = crop.Y + y * crop.Height / h, y1 = Math.Max(y0 + 1, crop.Y + (y + 1) * crop.Height / h);
            for (var x = 0; x < w; x++)
            {
                int x0 = crop.X + x * crop.Width / w, x1 = Math.Max(x0 + 1, crop.X + (x + 1) * crop.Width / w);
                double b = 0, g = 0, r = 0;
                var count = 0;
                for (var sy = y0; sy < y1; sy += Math.Max(1, (y1 - y0) / 6))
                {
                    for (var sx = x0; sx < x1; sx += Math.Max(1, (x1 - x0) / 6))
                    {
                        var i = (sy * pixels.Width + sx) * 4;
                        b += pixels.Bgra[i];
                        g += pixels.Bgra[i + 1];
                        r += pixels.Bgra[i + 2];
                        count++;
                    }
                }
                channels[0][y * w + x] = b / count;
                channels[1][y * w + x] = g / count;
                channels[2][y * w + x] = r / count;
            }
        }
        for (var c = 0; c < 3; c++)
        {
            for (var pass = 0; pass < 3; pass++)
            {
                channels[c] = BoxBlur(channels[c], w, h, 2, horizontal: true);
                channels[c] = BoxBlur(channels[c], w, h, 2, horizontal: false);
            }
        }
        var output = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            output[i * 4] = (byte)Math.Round(channels[0][i]);
            output[i * 4 + 1] = (byte)Math.Round(channels[1][i]);
            output[i * 4 + 2] = (byte)Math.Round(channels[2][i]);
            output[i * 4 + 3] = 255;
        }
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, output, w * 4);
        bitmap.Freeze();
        Blurred.AddOrUpdate(pixels, Tuple.Create(crop, (BitmapSource)bitmap));
        return bitmap;
    }

    private static T Frozen<T>(T brush) where T : Brush
    {
        brush.Freeze();
        return brush;
    }
}
