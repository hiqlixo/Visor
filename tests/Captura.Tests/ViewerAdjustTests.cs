using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Editor;
using static Captura.Tests.ViewerTests;

namespace Captura.Tests;

/// <summary>Lote 2 vindo do XnView: ajustes rápidos, modo documento, painel de informações e remover localização.</summary>
[Collection(WindowTests.Name)]
public class ViewerAdjustTests
{
    [Fact]
    public void AdjustmentsMoveTheTonesTheRightWay()
    {
        // Uma linha com tons de 60 a 180 e um ponto colorido no fim.
        var bgra = new byte[8 * 4];
        for (var x = 0; x < 7; x++)
            bgra[x * 4] = bgra[x * 4 + 1] = bgra[x * 4 + 2] = (byte)(60 + x * 20);
        bgra[28] = 40; bgra[29] = 80; bgra[30] = 200; // B, G, R
        var image = ImagePixels.FromBgra(bgra, 8, 1, hasAlpha: false);
        int Gray(ImagePixels p, int x) => p.Bgra[x * 4 + 2];

        Assert.Equal(image.Bgra, new Adjustments().Apply(image).Bgra);

        var brighter = new Adjustments(Brightness: 50).Apply(image);
        Assert.True(Gray(brighter, 3) > Gray(image, 3) + 20, "o meio devia clarear");
        var contrast = new Adjustments(Contrast: 50).Apply(image);
        Assert.True(Gray(contrast, 0) < 60 && Gray(contrast, 6) > 180, "as pontas deviam se afastar");

        var auto = new Adjustments(Auto: true).Apply(image);
        Assert.True(Gray(auto, 0) < 10 && Gray(auto, 6) > 245, $"{Gray(auto, 0)}..{Gray(auto, 6)}: devia esticar até preto e branco");

        var gray = new Adjustments(Gray: true).Apply(image);
        Assert.Equal(gray.Bgra[28], gray.Bgra[30]);
        Assert.Equal(gray.Bgra, new Adjustments(Saturation: -100).Apply(image).Bgra);
        var vivid = new Adjustments(Saturation: 60).Apply(image);
        Assert.True(vivid.Bgra[30] - vivid.Bgra[28] > bgra[30] - bgra[28], "as cores deviam ficar mais fortes");
    }

    [Fact]
    public void SharpeningPushesEdgesApart()
    {
        // Metade de baixo escura (80), de cima clara (170): a borda fica mais marcada.
        int width = 6, height = 6;
        var bgra = new byte[width * height * 4];
        for (var i = 0; i < bgra.Length; i += 4)
            bgra[i] = bgra[i + 1] = bgra[i + 2] = (byte)(i / 4 / width < 3 ? 170 : 80);
        var sharp = new Adjustments(Sharpness: 100).Apply(ImagePixels.FromBgra(bgra, width, height, hasAlpha: false));
        Assert.True(sharp.Bgra[(2 * width + 2) * 4] > 170, "o lado claro da borda devia clarear");
        Assert.True(sharp.Bgra[(3 * width + 2) * 4] < 80, "o lado escuro devia escurecer");
        Assert.Equal(170, sharp.Bgra[(0 * width + 2) * 4]); // longe da borda, nada muda
    }

    [Fact]
    public void DocumentModeWhitensUnevenPaperAndKeepsTheText()
    {
        // "Foto de papel": luz de 140 (esquerda, na sombra) a 220 (direita), com linhas de texto escuro.
        int width = 400, height = 300;
        var bgra = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var paper = 140 + 80.0 * x / width;
                var ink = y % 40 is >= 18 and < 24 && x % 30 < 20;
                var value = (byte)(ink ? paper * 0.3 : paper);
                var i = (y * width + x) * 4;
                bgra[i] = (byte)(value * 0.9); // papel um pouco amarelado
                bgra[i + 1] = value;
                bgra[i + 2] = value;
            }
        }
        var page = new Adjustments(Document: true).Apply(ImagePixels.FromBgra(bgra, width, height, hasAlpha: false));
        int At(int x, int y) => page.Bgra[(y * width + x) * 4 + 1];
        Assert.True(At(10, 5) >= 245 && At(390, 5) >= 245, $"papel na sombra {At(10, 5)} e na luz {At(390, 5)}: os dois deviam ficar brancos");
        Assert.True(At(5, 20) <= 90 && At(395 - 395 % 30 + 5, 20) <= 90, $"texto {At(5, 20)} e {At(365, 20)}: devia continuar escuro");
        var text = (20 * width + 5) * 4;
        Assert.Equal(page.Bgra[text], page.Bgra[text + 2]); // cinza: R = G = B
    }

    [Fact]
    public void AdjustingInTheEditorIsUndoableAndRendersTheDialog()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(Solid(120, 80, Color.FromRgb(100, 100, 100)), null));
            try
            {
                window.ApplyAdjustments(new Adjustments(Brightness: 60));
                Assert.True(window.Document.Pixels.Bgra[0] > 130);
                Assert.Null(window.Document.Turn);
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Assert.Equal(100, window.Document.Pixels.Bgra[0]);
            }
            finally
            {
                window.CloseWithoutSaving();
            }

            var dialog = AdjustDialog.CreateForPreview(ImagePixels.From(EditorWindowTests.SampleImage()));
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = -20000;
            dialog.Top = -20000;
            dialog.ShowActivated = false;
            dialog.Show();
            EditorWindowTests.Pump();
            EditorWindowTests.SaveWindow(dialog, "ajustes.png");
            dialog.Close();
        });
    }

    [Fact]
    public void PhotoInfoReadsCameraDateExposureAndPlace()
    {
        Sta.Run(() =>
        {
            var info = PhotoInfo.Read(ImageFiles.Load(WriteIphonePhoto("info")).Metadata);
            Assert.Equal("Apple iPhone 13", info.Camera);
            Assert.Equal("1 de novembro de 2026, 09:30", info.Taken);
            Assert.Equal("f/1.6 · 1/120 s · ISO 50 · 5.1 mm", info.Exposure);
            var (latitude, longitude) = info.Location!.Value;
            Assert.Equal(-23.555, latitude, 3);
            Assert.Equal(-46.633, longitude, 3);

            Assert.Null(PhotoInfo.Read(null).Location);
        });
    }

    [Fact]
    public void InfoPanelShowsThePhotoAndRemovesTheLocationWithoutTouchingIt()
    {
        Sta.Run(() =>
        {
            var file = WriteIphonePhoto("sem-local");
            var scan = ViewerToolsTests.ScanData(File.ReadAllBytes(file));
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            try
            {
                window.HandleKeyPress(Key.I, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.InfoPanel.Visibility);
                Assert.Contains(Texts(window), t => t == "Apple iPhone 13");
                Assert.Contains(Texts(window), t => t.StartsWith("-23.55"));
                window.Height = 760; // o painel inteiro no print
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "informacoes.png");

                window.RemoveLocation(confirm: false);
                var after = File.ReadAllBytes(file);
                Assert.Equal(scan, ViewerToolsTests.ScanData(after));  // a foto em si não mudou
                var loaded = ImageFiles.Load(file);
                var info = PhotoInfo.Read(loaded.Metadata);
                Assert.Null(info.Location);
                Assert.Equal("Apple iPhone 13", info.Camera);         // o resto ficou
                Assert.Equal("1 de novembro de 2026, 09:30", info.Taken);
                Assert.Equal(1, ImageFiles.Orientation(loaded.Metadata));
                Assert.Null(PhotoInfo.Read(window.Document.Metadata).Location); // salvar depois não traz o GPS de volta
                Assert.Null(ImageFiles.WithoutLocation(after));
                Assert.DoesNotContain(Texts(window), t => t.StartsWith("-23.55"));

                window.HandleKeyPress(Key.I, ModifierKeys.None);
                Assert.Equal(Visibility.Collapsed, window.InfoPanel.Visibility);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void LocationInXmpIsBlankedToo()
    {
        Sta.Run(() =>
        {
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Solid(16, 16, Colors.Gray)));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            var jpeg = stream.ToArray();
            var xml = """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description xmlns:exif="http://ns.adobe.com/exif/1.0/" exif:GPSLatitude="23,33.3S"><exif:GPSLongitude>46,38.0W</exif:GPSLongitude></rdf:Description></rdf:RDF></x:xmpmeta>""";
            var content = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0" + xml);
            byte[] segment = [0xFF, 0xE1, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2), .. content];
            byte[] withXmp = [.. jpeg.AsSpan(0, 2), .. segment, .. jpeg.AsSpan(2)];

            var stripped = ImageFiles.WithoutLocation(withXmp);
            Assert.NotNull(stripped);
            Assert.Equal(withXmp.Length, stripped.Length);
            var text = Encoding.ASCII.GetString(stripped);
            Assert.DoesNotContain("23,33.3S", text);
            Assert.DoesNotContain("46,38.0W", text);
            Assert.Contains("exif:GPSLatitude=\"        \"", text);
        });
    }

    /// <summary>JPEG como o de um iPhone: marca, modelo, data, exposição e GPS (São Paulo).</summary>
    private static string WriteIphonePhoto(string name)
    {
        static ulong Rational(uint numerator, uint denominator) => numerator | ((ulong)denominator << 32);
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=271}", "Apple");
        metadata.SetQuery("/app1/ifd/{ushort=272}", "iPhone 13");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
        metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:11:01 09:30:00");
        metadata.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)50);
        metadata.SetQuery("/app1/ifd/exif/{ushort=33437}", Rational(16, 10));
        metadata.SetQuery("/app1/ifd/exif/{ushort=33434}", Rational(1, 120));
        metadata.SetQuery("/app1/ifd/exif/{ushort=37386}", Rational(51, 10));
        metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "S");
        metadata.SetQuery("/app1/ifd/gps/{ushort=2}", new[] { Rational(23, 1), Rational(33, 1), Rational(1800, 100) });
        metadata.SetQuery("/app1/ifd/gps/{ushort=3}", "W");
        metadata.SetQuery("/app1/ifd/gps/{ushort=4}", new[] { Rational(46, 1), Rational(38, 1), Rational(0, 1) });
        var file = Path.Combine(FreshFolder("foto-" + name), "IMG_0001.jpg");
        File.WriteAllBytes(file, EncodeJpeg(Halves(64, 48), metadata));
        return file;
    }

    private static List<string> Texts(EditorWindow window) =>
        window.InfoRows.Children.OfType<TextBlock>().Select(t => t.Text).ToList();
}
