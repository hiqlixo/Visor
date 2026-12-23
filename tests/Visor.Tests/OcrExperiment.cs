using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace Visor.Tests;

public class OcrExperiment
{
    private sealed record Sample(BitmapSource Image, string[][] Cells, double[] Columns, double RowHeight, Color Back, string Name);

    private static readonly string[] Items = ["Transporte", "Passeios", "Alimentação", "Hospedagem", "Compras", "Seguro", "Café da manhã", "Ingressos", "Táxi", "Lembranças", "Museu", "Farmácia"];

    private static Sample Make(Random random, int index)
    {
        double[] sizes = [12, 13, 14, 15, 16, 18];
        string[] fonts = ["Segoe UI", "Arial", "Verdana"];
        var size = sizes[random.Next(sizes.Length)];
        var font = fonts[random.Next(fonts.Length)];
        var dark = random.Next(4) == 0;
        var kind = random.Next(5);
        string Number() => kind switch
        {
            0 => "€ " + random.Next(1, 20) * 5,
            1 => "R$ " + (random.Next(1, 400) * 0.5m).ToString("N2", CultureInfo.GetCultureInfo("pt-BR")),
            2 => random.Next(0, 100).ToString(CultureInfo.InvariantCulture),
            3 => random.Next(0, 101) + "%",
            _ => random.Next(0, 4000).ToString("N0", CultureInfo.GetCultureInfo("pt-BR")),
        };
        var rows = random.Next(4, 10);
        var cells = new string[rows][];
        cells[0] = ["Item", "Por dia", "Quantidade", "Total"];
        for (var r = 1; r < rows; r++)
            cells[r] = [Items[random.Next(Items.Length)], Number(), Number(), Number()];
        double[] columns = [16, 200, 330, 470, 600];
        var height = Math.Round(size * (1.8 + random.NextDouble()));
        var back = dark ? Color.FromRgb(0x20, 0x22, 0x2A) : Colors.White;
        var fore = new SolidColorBrush(dark ? Color.FromRgb(0xE6, 0xE8, 0xEE) : Color.FromRgb(0x1F, 0x29, 0x37));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, 0, 600, rows * height));
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < 4; c++)
                {
                    var text = new FormattedText(cells[r][c], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), size, fore, 1);
                    dc.DrawText(text, new Point(columns[c], Math.Round(r * height + (height - text.Height) / 2)));
                }
        }
        var target = new RenderTargetBitmap(600, (int)(rows * height), 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return new Sample(target, cells, columns, height, back, $"{index}: {font} {size} tipo {kind}{(dark ? " escuro" : "")}");
    }

    private static BitmapSource Scaled(BitmapSource image, double scale)
    {
        if (scale == 1)
            return image;
        var result = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        result.Freeze();
        return result;
    }

    private static List<(string Text, Rect Box)> Read(OcrEngine engine, BitmapSource image, double scale)
    {
        var converted = new FormatConvertedBitmap(Scaled(image, scale), PixelFormats.Bgra32, null, 0);
        int width = converted.PixelWidth, height = converted.PixelHeight;
        var pixels = new byte[width * height * 4];
        converted.CopyPixels(pixels, width * 4, 0);
        using var software = SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(pixels), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        var result = Task.Run(async () => await engine.RecognizeAsync(software)).GetAwaiter().GetResult();
        return [.. result.Lines.SelectMany(l => l.Words).Select(w => (w.Text, new Rect(w.BoundingRect.X / scale, w.BoundingRect.Y / scale, w.BoundingRect.Width / scale, w.BoundingRect.Height / scale)))];
    }

    private static string In(List<(string Text, Rect Box)> words, Rect area) => string.Join(" ", words
        .Where(w => area.Contains(new Point(w.Box.X + w.Box.Width / 2, w.Box.Y + w.Box.Height / 2))).OrderBy(w => w.Box.X).Select(w => w.Text));

    /// <summary>O recorte, repetido <paramref name="times"/> vezes numa linha, com margem da cor do fundo.</summary>
    private static BitmapSource Tile(BitmapSource image, Rect area, Color back, int times, double margin, double gap, BitmapSource? prefix = null)
    {
        var crop = new CroppedBitmap(image, new Int32Rect((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height));
        var visual = new DrawingVisual();
        var width = (int)(margin * 2 + times * area.Width + (times - 1) * gap);
        var height = (int)(margin * 2 + area.Height);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, 0, width, height));
            for (var i = 0; i < times; i++)
                dc.DrawImage(crop, new Rect(margin + i * (area.Width + gap), margin, area.Width, area.Height));
        }
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>A área justa do que há de tinta na célula.</summary>
    private static Rect Ink(BitmapSource image, Rect area, Color back)
    {
        int width = (int)area.Width, height = (int)area.Height;
        var pixels = new byte[width * height * 4];
        new CroppedBitmap(image, new Int32Rect((int)area.X, (int)area.Y, width, height)).CopyPixels(pixels, width * 4, 0);
        int left = width, top = height, right = 0, bottom = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                if (Math.Abs(pixels[i] - back.B) + Math.Abs(pixels[i + 1] - back.G) + Math.Abs(pixels[i + 2] - back.R) < 60)
                    continue;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
            }
        return right <= left ? Rect.Empty : new Rect(area.X + left, area.Y + top, right - left, bottom - top);
    }

    /// <summary>Pedaços postos numa linha só, com um espaço de <paramref name="gap"/> entre eles; o último é a célula.</summary>
    private static (BitmapSource Image, Rect Last) Line(BitmapSource image, List<Rect> parts, Color back, double gap, double margin, bool invert)
    {
        var top = parts.Min(p => p.Y);
        var bottom = parts.Max(p => p.Bottom);
        var visual = new DrawingVisual();
        var width = (int)(margin * 2 + parts.Sum(p => p.Width) + gap * (parts.Count - 1));
        var height = (int)(margin * 2 + bottom - top);
        var last = Rect.Empty;
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, 0, width, height));
            var x = margin;
            foreach (var part in parts)
            {
                last = new Rect(x, 0, part.Width, height);
                dc.DrawImage(new CroppedBitmap(image, new Int32Rect((int)part.X, (int)part.Y, (int)part.Width, (int)part.Height)), new Rect(x, margin + part.Y - top, part.Width, part.Height));
                x += Math.Round(part.Width + gap);
            }
        }
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        if (!invert)
            return (target, last);
        var pixels = new byte[width * height * 4];
        target.CopyPixels(pixels, width * 4, 0);
        for (var i = 0; i < pixels.Length; i++)
            if (i % 4 != 3)
                pixels[i] = (byte)(255 - pixels[i]);
        var inverted = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        inverted.Freeze();
        return (inverted, last);
    }

    [Fact]
    public void Compare() => Sta.Run(() =>
    {
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ocr"));
        foreach (var language in OcrEngine.AvailableRecognizerLanguages)
        {
            var engine = OcrEngine.TryCreateFromLanguage(language);
            var random = new Random(42);
            using var output = new StreamWriter(Path.Combine(Path.GetTempPath(), "ocr", language.LanguageTag + ".jsonl"));
            for (var t = 0; t < 150; t++)
            {
                var sample = Make(random, t);
                var words = Read(engine, sample.Image, 2);
                Dictionary<double, List<(string, Rect)>> full = [];
                Rect Area(int r, int c)
                {
                    var area = new Rect(sample.Columns[c] - 10, r * sample.RowHeight, sample.Columns[c + 1] - sample.Columns[c], sample.RowHeight);
                    if (area.Right > 600)
                        area.Width = 600 - area.X;
                    return area;
                }
                var read = sample.Cells.Select((row, r) => row.Select((_, c) => In(words, Area(r, c))).ToArray()).ToArray();
                var cells = new List<object>();
                for (var r = 0; r < sample.Cells.Length; r++)
                    for (var c = 0; c < 4; c++)
                    {
                        if (read[r][c].Length > 0)
                            continue;
                        var area = Area(r, c);
                        var got = new Dictionary<string, string>();
                        foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2.25, 3 })
                        {
                            if (!full.TryGetValue(scale, out var again))
                                full[scale] = again = Read(engine, sample.Image, scale);
                            got[$"inteira x{scale}"] = In(again, area);
                        }
                        Rect Tight(int column)
                        {
                            var ink = Ink(sample.Image, Area(r, column), sample.Back);
                            if (ink.IsEmpty)
                                return ink;
                            ink.Inflate(1, 1);
                            ink.Intersect(new Rect(0, 0, 600, sample.Image.PixelHeight));
                            return ink;
                        }
                        var ink = Tight(c);
                        if (ink.IsEmpty)
                            continue;
                        var word = Math.Round(ink.Height * 0.7);
                        var margin = Math.Round(ink.Height);
                        var lines = new Dictionary<string, List<Rect>>
                        {
                            ["linha junta"] = [.. Enumerable.Range(0, 4).Where(k => k != c).Append(c).Select(Tight).Where(k => !k.IsEmpty)],
                            ["item e celula"] = [Tight(0), ink],
                            ["item item celula"] = [Tight(0), Tight(0), ink],
                            ["seis vezes"] = [ink, ink, ink, ink, ink, ink],
                        };
                        foreach (var (name, parts) in lines)
                            foreach (var invert in new[] { false, true })
                                foreach (var scale in new[] { 1, 1.5, 2, 3 })
                                {
                                    var (image, last) = Line(sample.Image, parts, sample.Back, word, margin, invert);
                                    var again = Read(engine, image, scale);
                                    last.Inflate(word / 2, 0);
                                    got[$"{name}{(invert ? " invertida" : "")} x{scale}"] = In(again, last);
                                }
                        cells.Add(new { r, c, truth = sample.Cells[r][c], got });
                    }
                output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { sample.Name, sample.Cells, read, missed = cells }));
            }
        }
    });

    private static string Plain(string text) => text.Replace(" ", "");
}
