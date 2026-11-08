using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Batch;
using Captura.Editor;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;
using static Captura.Tests.ViewerTests;
using WinImaging = Windows.Graphics.Imaging;

namespace Captura.Tests;

/// <summary>Lote 3 vindo do XnView: converter e reduzir várias imagens, juntar imagens num PDF.</summary>
[Collection(WindowTests.Name)]
public class BatchTests
{
    [Fact]
    public void ConvertMakesUprightSmallerCopiesWithoutTheLocation()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("lote-converter");
            var output = Path.Combine(folder, "Convertidas");
            var photo = WritePhoto(folder, "IMG_0001.jpg", orientation: 6); // 64×48 deitada = 48×64 de pé

            var result = ImageBatch.Convert(photo, output, new ConvertOptions(BatchFormat.Jpeg, MaxSide: 32, Quality: 80, RemoveLocation: true));
            Assert.Equal(Path.Combine(output, "IMG_0001.jpg"), result.Output);
            var copy = ImageFiles.Load(result.Output);
            Assert.Equal((24, 32), (copy.Pixels.Width, copy.Pixels.Height));
            Assert.Equal(1, ImageFiles.Orientation(copy.Metadata));
            var info = PhotoInfo.Read(copy.Metadata);
            Assert.Null(info.Location);
            Assert.Equal("Apple iPhone 13", info.Camera);
            Assert.Equal("1 de novembro de 2026, 09:30", info.Taken);
            Assert.NotNull(PhotoInfo.Read(ImageFiles.Load(photo).Metadata).Location); // a original não mudou

            // De novo para a mesma pasta: não substitui, ganha (2).
            var again = ImageBatch.Convert(photo, output, new ConvertOptions(RemoveLocation: false));
            Assert.Equal(Path.Combine(output, "IMG_0001 (2).jpg"), again.Output);
            Assert.NotNull(PhotoInfo.Read(ImageFiles.Load(again.Output).Metadata).Location);
        });
    }

    [Fact]
    public void ConvertHandlesTransparencyFormatsAndKeepsTheBetterOriginal()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("lote-formatos");
            var output = Path.Combine(folder, "saida");
            var png = Path.Combine(folder, "recorte.png");
            File.WriteAllBytes(png, Encode(new PngBitmapEncoder(), RedSquare()));

            // PNG transparente → JPEG: o transparente vira branco. "Manter" continua PNG, transparente.
            var jpeg = ImageFiles.Load(ImageBatch.Convert(png, output, new ConvertOptions(BatchFormat.Jpeg)).Output).Pixels;
            var (r, g, b) = PixelAt(jpeg, 1, 1);
            Assert.True(r > 245 && g > 245 && b > 245, $"canto ({r}, {g}, {b}) devia ser branco");
            var kept = ImageBatch.Convert(png, output, new ConvertOptions(BatchFormat.Keep));
            Assert.EndsWith("recorte.png", kept.Output);
            Assert.True(ImageFiles.Load(kept.Output).Pixels.HasAlpha);

            // HEIC/TIFF → JPEG leva a data e a câmera (aqui um TIFF, que o WPF sabe gravar com EXIF).
            var metadata = new BitmapMetadata("tiff");
            metadata.SetQuery("/ifd/{ushort=271}", "Canon");
            metadata.SetQuery("/ifd/{ushort=272}", "Canon EOS R6");
            metadata.SetQuery("/ifd/exif/{ushort=36867}", "2026:10:31 18:45:00");
            var tiff = Path.Combine(folder, "foto.tif");
            File.WriteAllBytes(tiff, Encode(new TiffBitmapEncoder(), Halves(40, 30), metadata));
            var fromTiff = ImageBatch.Convert(tiff, output, new ConvertOptions(BatchFormat.Keep));
            Assert.EndsWith("foto.tif", fromTiff.Output);
            var asJpeg = PhotoInfo.Read(ImageFiles.Load(ImageBatch.Convert(tiff, output, new ConvertOptions(BatchFormat.Jpeg)).Output).Metadata);
            Assert.Equal("Canon EOS R6", asJpeg.Camera);
            Assert.Equal("31 de outubro de 2026, 18:45", asJpeg.Taken);

            // JPEG já bem compactado, "Manter" sem reduzir e qualidade 100: a cópia ficaria maior, então vai o original.
            var small = Path.Combine(folder, "pequena.jpg");
            var smallBytes = Encode(new JpegBitmapEncoder { QualityLevel = 40 }, Halves(64, 48));
            File.WriteAllBytes(small, smallBytes);
            var same = ImageBatch.Convert(small, output, new ConvertOptions(BatchFormat.Keep, Quality: 100));
            Assert.Equal(smallBytes, File.ReadAllBytes(same.Output));
        });
    }

    [Fact]
    public async Task PdfHasOnePagePerImageAndWindowsOpensIt()
    {
        var target = "";
        byte[] passthrough = [];
        PdfResult? result = null;
        Sta.Run(() =>
        {
            var folder = FreshFolder("lote-pdf");
            var wide = Path.Combine(folder, "1-larga.jpg");
            passthrough = Encode(new JpegBitmapEncoder { QualityLevel = 90 }, Solid(400, 300, Color.FromRgb(220, 30, 30)));
            File.WriteAllBytes(wide, passthrough);
            var cutout = Path.Combine(folder, "2-recorte.png");
            File.WriteAllBytes(cutout, Encode(new PngBitmapEncoder(), RedSquare()));
            var lying = WritePhoto(folder, "3-deitada.jpg", orientation: 6);
            var broken = Path.Combine(folder, "4-quebrada.png");
            File.WriteAllText(broken, "não é uma imagem");
            var print = Path.Combine(folder, "5-print.png");
            File.WriteAllBytes(print, Encode(new PngBitmapEncoder(), Solid(300, 200, Color.FromRgb(90, 90, 90))));
            var screen = WriteImage(folder, "6-tela.png", EditorWindowTests.SampleImage());

            target = Path.Combine(folder, "junto.pdf");
            using var stream = File.Create(target);
            result = PdfBook.Create([wide, cutout, lying, broken, print, screen], stream, "Exame de sangue", new PdfOptions(MaxSide: 0));
        });

        Assert.Equal(5, result!.Pages);
        Assert.Equal("4-quebrada.png", Path.GetFileName(Assert.Single(result.Failed).File));
        var bytes = File.ReadAllBytes(target);
        AssertCrossReferences(bytes);
        Assert.True(bytes.AsSpan().IndexOf(passthrough) > 0, "o JPEG de pé devia entrar inteiro, sem recomprimir");
        var text = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/FlateDecode", text);              // PNG sem perda
        Assert.Contains("/ColorSpace /DeviceGray", text);   // o print cinza vai com um canal só
        Assert.Contains("/Title <FEFF", text);

        var document = await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(target));
        Assert.Equal(5u, document.PageCount);
        var sizes = Enumerable.Range(0, 4).Select(i =>
        {
            using var page = document.GetPage((uint)i);
            return page.Size;
        }).ToArray();
        Assert.True(sizes[0].Width > sizes[0].Height, "foto larga devia ir em A4 deitado");
        Assert.True(sizes[1].Width < sizes[1].Height && sizes[2].Width < sizes[2].Height, "as em pé, em A4 em pé");
        Assert.Equal(841.89 / 595.28, sizes[1].Height / sizes[1].Width, 2);

        // O Windows desenha a 1ª página: vermelho no meio, branco na margem.
        var (pixels, width, height) = await Render(document, 0, 600);
        var middle = Pixel(pixels, width, width / 2, height / 2);
        Assert.True(middle.R > 180 && middle.G < 80, $"meio da página {middle}");
        var edge = Pixel(pixels, width, 3, 3);
        Assert.True(edge.R > 245 && edge.G > 245 && edge.B > 245, $"margem {edge}");

        // A 2ª: 40×40 px fica do tamanho de tela (30 pontos), sem ampliar; o transparente vira branco, o quadrado continua vermelho.
        (pixels, width, height) = await Render(document, 1, 600);
        var square = Pixel(pixels, width, width / 2, height / 2);
        Assert.True(square.R > 180 && square.G < 80, $"quadrado {square}");
        var ring = Pixel(pixels, width, width / 2 + 11, height / 2);
        Assert.True(ring.R > 245 && ring.G > 245 && ring.B > 245, $"fundo transparente do recorte {ring}");

        // Para revisão visual: como o Windows desenha a página do print de tela.
        using var page = document.GetPage(4);
        using var png = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(png, new PdfPageRenderOptions { DestinationWidth = 1100 });
        await using var file = File.Create(Path.Combine(Path.GetTempPath(), "Captura-testes", "lote-pdf-pagina.png"));
        await png.AsStreamForRead().CopyToAsync(file);
    }

    [Fact]
    public void PdfPagesCanBeTheImageSizeAndDocumentModeGoesGray()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("lote-pdf-documento");
            var photo = WritePhoto(folder, "receita.jpg", orientation: 1);
            using var stream = new MemoryStream();
            PdfBook.Create([photo], stream, "Receita", new PdfOptions(A4: false, Document: true));
            var text = Encoding.Latin1.GetString(stream.ToArray());
            Assert.Contains("/MediaBox [0 0 48 36]", text); // 64×48 px a 96 dpi = 48×36 pontos
            Assert.Contains("/ColorSpace /DeviceGray", text);
            Assert.Contains("/DCTDecode", text);
            AssertCrossReferences(stream.ToArray());
        });
    }

    [Fact]
    public void BatchWindowListsReordersConvertsAndBuildsThePdf()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("lote-janela");
            var files = new[]
            {
                WritePhoto(folder, "IMG_0001.jpg", orientation: 6),
                WriteImage(folder, "print 2.png", EditorWindowTests.SampleImage()),
                WriteImage(folder, "print 10.png", Solid(320, 200, Color.FromRgb(40, 120, 200))),
            };
            BatchWindow.OpenPath = _ => { };
            BatchWindow.Reveal = _ => { };
            var window = BatchWindow.Create([folder, files[0]]); // a pasta entra com as imagens dentro; repetida não duplica
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                Assert.Equal(["IMG_0001.jpg", "print 2.png", "print 10.png"], window.Files.Select(Path.GetFileName));
                PumpUntil(() => window.DetailsShown == 3);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "lote.png");
                window.PdfMode = true;
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "lote-pdf.png");
                window.PdfMode = false;

                // "print 10" sobe para o 2º lugar.
                window.SelectAt(2);
                window.MoveSelected(-1);
                Assert.Equal(["IMG_0001.jpg", "print 10.png", "print 2.png"], window.Files.Select(Path.GetFileName));

                window.StartConvert();
                Assert.True(window.IsBusy);
                PumpUntil(() => !window.IsBusy, 20000);
                Assert.StartsWith("3 imagens convertidas", window.StatusText);
                Assert.Equal(3, Directory.GetFiles(Path.Combine(folder, "Convertidas"), "*.jpg").Length);

                window.PdfMode = true;
                var pdf = Path.Combine(folder, "tudo.pdf");
                window.StartPdf(pdf);
                PumpUntil(() => !window.IsBusy, 20000);
                Assert.StartsWith("PDF pronto: 3 páginas", window.StatusText);
                Assert.True(File.Exists(pdf));
                Assert.Empty(Directory.GetFiles(folder, "~*")); // o temporário sumiu
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>Cada número do "xref" tem que apontar exatamente para o começo do objeto (senão leitores exigentes recusam).</summary>
    private static void AssertCrossReferences(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf); // um caractere por byte: posição no texto = posição no arquivo
        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        var marker = text.LastIndexOf("startxref\n", StringComparison.Ordinal);
        var start = int.Parse(text[(marker + 10)..].Split('\n')[0]);
        var lines = text[start..].Split('\n');
        Assert.Equal("xref", lines[0]);
        var count = int.Parse(lines[1].Split(' ')[1]);
        for (var n = 1; n < count; n++)
        {
            var offset = int.Parse(lines[2 + n][..10]);
            Assert.StartsWith($"{n} 0 obj", text[offset..]);
        }
    }

    private static async Task<(byte[] Pixels, int Width, int Height)> Render(PdfDocument document, uint index, uint width)
    {
        using var page = document.GetPage(index);
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = width });
        var decoder = await WinImaging.BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(WinImaging.BitmapPixelFormat.Bgra8, WinImaging.BitmapAlphaMode.Ignore, new WinImaging.BitmapTransform(),
            WinImaging.ExifOrientationMode.IgnoreExifOrientation, WinImaging.ColorManagementMode.DoNotColorManage);
        return (data.DetachPixelData(), (int)decoder.PixelWidth, (int)decoder.PixelHeight);
    }

    private static (byte R, byte G, byte B) Pixel(byte[] bgra, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return (bgra[i + 2], bgra[i + 1], bgra[i]);
    }

    [Fact]
    public void PdfKeepsTheJpegButNotItsLocationNorTheAttachedVideo()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("lote-pdf-privacidade");
            // Foto de celular de pé, com GPS, e o vídeo das "fotos com movimento" grudado depois do fim do JPEG.
            var photo = WritePhoto(folder, "movimento.jpg", orientation: 1);
            var original = File.ReadAllBytes(photo);
            File.WriteAllBytes(photo, [.. original, .. "\0\0\0\u0018ftypmp42 video com som"u8]);

            var target = Path.Combine(folder, "foto.pdf");
            using (var stream = File.Create(target))
                Assert.Equal(1, PdfBook.Create([photo], stream, "Foto", new PdfOptions()).Pages);

            var bytes = File.ReadAllBytes(target);
            AssertCrossReferences(bytes);
            var text = Encoding.Latin1.GetString(bytes);
            Assert.Contains("/DCTDecode", text);  // continua sem recomprimir
            Assert.DoesNotContain("iPhone 13", text); // nem câmera
            Assert.DoesNotContain("ftypmp42", text);  // nem o vídeo
            Assert.Null(ImageFiles.WithoutLocation(ImageFiles.ImageOnly(original)!)); // nem GPS
        });
    }

    /// <summary>JPEG como o de um celular: câmera, data, GPS e a orientação pedida (pixels 64×48: metade vermelha, metade azul).</summary>
    private static string WritePhoto(string folder, string name, int orientation)
    {
        static ulong Rational(uint numerator, uint denominator) => numerator | ((ulong)denominator << 32);
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=271}", "Apple");
        metadata.SetQuery("/app1/ifd/{ushort=272}", "iPhone 13");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation);
        metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:11:01 09:30:00");
        metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "S");
        metadata.SetQuery("/app1/ifd/gps/{ushort=2}", new[] { Rational(23, 1), Rational(33, 1), Rational(18, 1) });
        metadata.SetQuery("/app1/ifd/gps/{ushort=3}", "W");
        metadata.SetQuery("/app1/ifd/gps/{ushort=4}", new[] { Rational(46, 1), Rational(38, 1), Rational(0, 1) });
        var file = Path.Combine(folder, name);
        File.WriteAllBytes(file, EncodeJpeg(Halves(64, 48), metadata));
        return file;
    }

    private static string WriteImage(string folder, string name, BitmapSource image)
    {
        var file = Path.Combine(folder, name);
        File.WriteAllBytes(file, Encode(new PngBitmapEncoder(), image));
        return file;
    }

    private static byte[] Encode(BitmapEncoder encoder, BitmapSource image, BitmapMetadata? metadata = null)
    {
        encoder.Frames.Add(BitmapFrame.Create(image, null, metadata, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Quadrado vermelho opaco no meio de um fundo transparente, 40×40.</summary>
    private static BitmapSource RedSquare()
    {
        const int side = 40;
        var pixels = new byte[side * side * 4];
        for (var y = 10; y < 30; y++)
        {
            for (var x = 10; x < 30; x++)
            {
                var i = (y * side + x) * 4;
                pixels[i + 2] = 255;
                pixels[i + 3] = 255;
            }
        }
        var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
