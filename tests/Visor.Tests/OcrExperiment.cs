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
    public void Product() => Sta.Run(() =>
    {
        foreach (var language in new[] { Visor.Recognition.OcrLanguage.English, Visor.Recognition.OcrLanguage.Portuguese })
        {
            var random = new Random(4242);
            int right = 0, wrong = 0, empty = 0, noted = 0, shape = 0, before = 0;
            var clock = new System.Diagnostics.Stopwatch();
            var examples = new List<string>();
            var engine = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l => l.LanguageTag.StartsWith(language == Visor.Recognition.OcrLanguage.English ? "en" : "pt", StringComparison.OrdinalIgnoreCase));
            if (engine is null)
                continue;
            for (var t = 0; t < 150; t++)
            {
                var sample = Make(random, t);
                var basic = Visor.Recognition.TableLayout.Build(Read(OcrEngine.TryCreateFromLanguage(engine), sample.Image, 2).Select(w => new Visor.Recognition.OcrWordBox(w.Text, w.Box)));
                clock.Start();
                var table = Task.Run(() => Visor.Recognition.TextRecognition.RecognizeTableAsync(sample.Image, language)).GetAwaiter().GetResult();
                clock.Stop();
                noted += table.Unread;
                if (table.Rows.Count != sample.Cells.Length || table.Columns != 4 || basic.Rows.Count != table.Rows.Count || basic.Columns != 4)
                {
                    shape++;
                    continue;
                }
                for (var r = 0; r < table.Rows.Count; r++)
                    for (var c = 0; c < 4; c++)
                    {
                        if (basic.Rows[r][c].Length > 0)
                            continue;
                        before++;
                        var got = table.Rows[r][c];
                        if (got.Length == 0) { empty++; examples.Add($"vazia: {sample.Cells[r][c]} ({sample.Name})"); }
                        else if (Plain(got) == Plain(sample.Cells[r][c])) right++;
                        else { wrong++; examples.Insert(0, $"trocada: {sample.Cells[r][c]} -> {got} ({sample.Name})"); }
                    }
            }
            Console.WriteLine($"=== {language}: puladas {before}, recuperadas {right}, trocadas {wrong}, vazias {empty}, avisadas {noted}, tabelas de outro formato {shape}, {clock.ElapsedMilliseconds / 150} ms por tabela");
            foreach (var example in examples.Take(40))
                Console.WriteLine("  " + example);
        }
    });

    private static string Plain(string text) => text.Replace(" ", "");
}
