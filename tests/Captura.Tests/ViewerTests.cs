using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;
using Captura.Editor;
using Captura.Output;

namespace Captura.Tests;

/// <summary>O editor como visualizador: abrir arquivos, percorrer a pasta, girar, redimensionar, transparência.</summary>
[Collection(WindowTests.Name)]
public class ViewerTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Captura-testes");

    [Fact]
    public void RotateAndFlipMovePixelsToTheRightPlace()
    {
        var pixels = ImagePixels.From(EditorDocumentTests.MakeImage(3, 2));
        static uint At(ImagePixels p, int x, int y) => BitConverter.ToUInt32(p.Bgra, (y * p.Width + x) * 4) & 0xFFFFFF;

        var clockwise = pixels.Rotate(clockwise: true);
        Assert.Equal((2, 3), (clockwise.Width, clockwise.Height));
        Assert.Equal(At(pixels, 0, 0), At(clockwise, 1, 0)); // canto de cima à esquerda vai para cima à direita
        Assert.Equal(At(pixels, 2, 1), At(clockwise, 0, 2)); // e o de baixo à direita, para baixo à esquerda
        Assert.Equal(At(pixels, 0, 0), At(pixels.Rotate(clockwise: false), 0, 2));
        Assert.Equal(pixels.Bgra, clockwise.Rotate(clockwise: false).Bgra);
        Assert.Equal(At(pixels, 0, 0), At(pixels.Flip(horizontal: true), 2, 0));
        Assert.Equal(At(pixels, 0, 0), At(pixels.Flip(horizontal: false), 0, 1));
    }

    [Fact]
    public void PhotosTakenSidewaysOpenUprightAndKeepTheirDateWhenSaved()
    {
        Sta.Run(() =>
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, "foto-deitada.jpg");
            // 40×20: metade esquerda vermelha, direita azul. Orientação 6: girar 90° no sentido do relógio para ver.
            var metadata = new BitmapMetadata("jpg");
            metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:10:31 10:00:00");
            File.WriteAllBytes(file, EncodeJpeg(Halves(40, 20), metadata));

            var loaded = ImageFiles.Load(file);
            Assert.Equal((20, 40), (loaded.Pixels.Width, loaded.Pixels.Height));
            Assert.True(PixelAt(loaded.Pixels, 10, 5).R > 200, "a metade vermelha devia estar em cima");
            Assert.True(PixelAt(loaded.Pixels, 10, 35).B > 200, "a metade azul devia estar embaixo");

            // Salvar de volta em JPEG: pixels já de pé, orientação 1 e a data da foto preservada.
            File.WriteAllBytes(file, ImageFiles.Encode(loaded.Pixels.Bitmap, file, loaded.Metadata));
            var again = ImageFiles.Load(file);
            Assert.Equal((20, 40), (again.Pixels.Width, again.Pixels.Height));
            Assert.Equal((ushort)1, again.Metadata!.GetQuery("/app1/ifd/{ushort=274}"));
            Assert.Equal("2026:10:31 10:00:00", again.Metadata.GetQuery("/app1/ifd/exif/{ushort=36867}"));
        });
    }

    [Fact]
    public void RotatingTheDocumentCarriesAnnotationsAndCrop()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorDocumentTests.MakeImage(100, 50), null);
            document.Add(new ArrowAnnotation(new Point(10, 5), new Point(90, 45), Colors.Red, 5));
            document.Add(new RectangleAnnotation(new Rect(10, 10, 20, 10), Colors.Red, 3));
            document.SetCrop(new PixelRect(10, 0, 80, 50));

            document.Rotate(clockwise: true);
            Assert.Equal((50, 100), (document.Pixels.Width, document.Pixels.Height));
            var arrow = (ArrowAnnotation)document.Annotations[0];
            Assert.Equal(new Point(45, 10), arrow.From); // (x, y) → (altura − y, x)
            Assert.Equal(new Point(5, 90), arrow.To);
            Assert.Equal(new Rect(30, 10, 10, 20), ((RectangleAnnotation)document.Annotations[1]).Rect);
            Assert.Equal(new PixelRect(0, 10, 50, 80), document.Crop);

            for (var i = 0; i < 3; i++)
                document.Rotate(clockwise: true);
            Assert.Equal(new Point(10, 5), ((ArrowAnnotation)document.Annotations[0]).From);
            Assert.Equal(new PixelRect(10, 0, 80, 50), document.Crop);

            for (var i = 0; i < 4; i++)
                document.Undo();
            Assert.Equal((100, 50), (document.Pixels.Width, document.Pixels.Height));
            document.Flip(horizontal: true);
            Assert.Equal(new Point(90, 5), ((ArrowAnnotation)document.Annotations[0]).From);
        });
    }

    [Fact]
    public void ResizingScalesTheImageAndTheAnnotations()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorDocumentTests.MakeImage(200, 100), null);
            document.Add(new LineAnnotation(new Point(20, 20), new Point(180, 80), Colors.Red, 8));
            document.Resize(100, 50);
            Assert.Equal((100, 50), document.OutputSize);
            var line = (LineAnnotation)document.Annotations[0];
            Assert.Equal(new Point(10, 10), line.From);
            Assert.Equal(4, line.Thickness, 3);
            var result = EditorRenderer.Render(document);
            Assert.Equal((100, 50), (result.PixelWidth, result.PixelHeight));

            // Com recorte, o tamanho pedido é o do recorte; a imagem inteira encolhe na mesma escala.
            document.Undo();
            document.SetCrop(new PixelRect(50, 20, 100, 60));
            document.Resize(50, 30);
            Assert.Equal((50, 30), document.OutputSize);
            Assert.Equal((50, 30), (document.Pixels.Width, document.Pixels.Height)); // só o recorte vira a nova imagem
            Assert.Equal(new PixelRect(0, 0, 50, 30), document.Crop);

            Assert.Equal(540, ResizeDialog.Proportional(960, 1920, 1080));
        });
    }

    [Fact]
    public void TransparentPngsStayTransparent()
    {
        Sta.Run(() =>
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, "transparente.png");
            File.WriteAllBytes(file, CaptureOutput.EncodePng(RedSquareOnTransparent()));

            var loaded = ImageFiles.Load(file);
            Assert.True(loaded.Pixels.HasAlpha);
            Assert.False(ImagePixels.From(EditorDocumentTests.MakeImage(4, 4)).HasAlpha); // capturas: o 4º byte é lixo, não alfa

            var document = new EditorDocument(loaded.Pixels, file, loaded.Metadata);
            var result = EditorRenderer.Render(document);
            Assert.Equal(PixelFormats.Bgra32, result.Format);
            var pixels = new byte[20 * 20 * 4];
            result.CopyPixels(pixels, 80, 0);
            Assert.Equal(0, pixels[3]);                          // canto transparente
            Assert.Equal(255, pixels[(10 * 20 + 10) * 4 + 3]);   // meio opaco

            // JPEG não tem transparência: o fundo vira branco.
            var jpeg = BitmapFrame.Create(new MemoryStream(ImageFiles.Encode(result, "x.jpg")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var corner = new byte[4];
            new FormatConvertedBitmap(jpeg, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(0, 0, 1, 1), corner, 4, 0);
            Assert.True(corner[0] > 240 && corner[1] > 240 && corner[2] > 240, string.Join(",", corner));

            document.Rotate(clockwise: true);
            Assert.True(document.Pixels.HasAlpha);
            document.SetFrame(new FrameStyle(0));
            Assert.Equal(PixelFormats.Bgr32, EditorRenderer.Render(document).Format); // com moldura, o fundo é o degradê
        });
    }

    [Fact]
    public void FolderListFollowsTheExplorerOrder()
    {
        var folder = FreshFolder("pasta-ordem");
        foreach (var name in new[] { "foto 10.png", "foto 2.png", "foto 1.jpg", "notas.txt", "Foto 3.webp" })
            File.WriteAllBytes(Path.Combine(folder, name), [0]);
        var names = ImageFiles.Siblings(Path.Combine(folder, "foto 2.png")).Select(Path.GetFileName);
        Assert.Equal(["foto 1.jpg", "foto 2.png", "Foto 3.webp", "foto 10.png"], names);
    }

    [Fact]
    public void OnlyFilesOutsideTheCapturesFolderAskBeforeOverwriting()
    {
        Assert.True(EditorWindow.NeedsOverwriteConfirmation(@"D:\Fotos\viagem.jpg"));
        Assert.False(EditorWindow.NeedsOverwriteConfirmation(Path.Combine(EditorWindow.SaveFolder, "Captura 1.png")));
        Assert.False(EditorWindow.NeedsOverwriteConfirmation(Path.Combine(Path.GetTempPath(), "Captura", "x.png")));
        Assert.True(EditorWindow.NeedsOverwriteConfirmation(EditorWindow.SaveFolder + @" antigas\x.png")); // só o começo do nome igual não conta
    }

    [Fact]
    public void ViewerWalksTheFolderRotatesSavesAndDeletes()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("visualizador");
            string Make(string name, Color color)
            {
                var path = Path.Combine(folder, name);
                File.WriteAllBytes(path, CaptureOutput.EncodePng(Solid(300, 200, color)));
                return path;
            }
            var red = Make("1 vermelho.png", Colors.Red);
            var green = Make("2 verde.png", Colors.Lime);
            var blue = Make("10 azul.png", Colors.Blue);

            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(red)));
            var removed = new List<string>();
            EditorWindow.Recycle = path =>
            {
                removed.Add(path);
                File.Delete(path);
            };
            try
            {
                void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
                {
                    window.HandleKeyPress(key, modifiers);
                    EditorWindowTests.Pump();
                }
                void Expect(string path) => PumpUntil(() => window.Document.Path == path);

                Press(Key.Right);
                Expect(green);
                Press(Key.Right);
                Expect(blue); // "10" vem depois de "2", como no Explorer
                Assert.True(window.Document.Pixels.Bgra[0] > 200, "a imagem azul devia estar na tela");
                Press(Key.Right);                        // já é a última: fica onde está
                Assert.Equal(blue, window.Document.Path);
                Press(Key.Home);
                Expect(red);
                Press(Key.End);
                Expect(blue);

                Press(Key.R, ModifierKeys.Control);      // gira para a direita
                Assert.Equal((200, 300), (window.Document.Pixels.Width, window.Document.Pixels.Height));
                Assert.True(window.HasUnsavedChanges);
                Press(Key.S, ModifierKeys.Control);      // pasta temporária: salva sem perguntar
                Assert.False(window.HasUnsavedChanges);
                Assert.Equal(200, ImageFiles.Load(blue).Pixels.Width);

                window.DeleteCurrentFile(confirm: false);
                Expect(green);                           // a última saiu: mostra a anterior
                Assert.Equal([blue], removed);
                Assert.False(File.Exists(blue));
                EditorWindowTests.SaveWindow(window, "visualizador.png");
            }
            finally
            {
                EditorWindow.Recycle = ImageFiles.MoveToRecycleBin;
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void PastedImageMovesAndTurnsWithTheDocument()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                window.PasteImage(Solid(100, 60, Colors.Lime));
                EditorWindowTests.Pump();
                var pasted = Assert.IsType<ImageAnnotation>(window.Document.Annotations[^1]);
                Assert.Equal(EditorTool.Select, window.Surface.Tool);
                Assert.Equal(window.Document.Annotations.Count - 1, window.Surface.Selected);
                Assert.Equal(new Size(100, 60), pasted.Rect.Size);
                Assert.Equal(Colors.Lime, CenterOf(EditorRenderer.Render(window.Document), pasted.Rect));

                window.Document.Rotate(clockwise: true);
                var turned = (ImageAnnotation)window.Document.Annotations[^1];
                Assert.Equal(new Size(60, 100), turned.Rect.Size);
                Assert.Equal((60, 100), (turned.Image.PixelWidth, turned.Image.PixelHeight));
                Assert.Equal(Colors.Lime, CenterOf(EditorRenderer.Render(window.Document), turned.Rect));
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void RendersTheViewerWithATransparentImageAndTheResizeDialog()
    {
        Sta.Run(() =>
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, "transparente-grande.png");
            File.WriteAllBytes(file, CaptureOutput.EncodePng(RedSquareOnTransparent(scale: 20)));
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            try
            {
                EditorWindowTests.SaveWindow(window, "visualizador-transparente.png");
            }
            finally
            {
                window.CloseWithoutSaving();
            }

            var dialog = ResizeDialog.CreateForPreview(1920, 1080);
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = -20000;
            dialog.Top = -20000;
            dialog.ShowActivated = false;
            dialog.Show();
            EditorWindowTests.Pump();
            EditorWindowTests.SaveWindow(dialog, "redimensionar.png");
            dialog.Close();
        });
    }

    internal static void PumpUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException("A imagem não abriu a tempo");
            EditorWindowTests.Pump();
            Thread.Sleep(10);
        }
    }

    internal static EditorWindow Offscreen(EditorWindow window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        EditorWindowTests.Pump();
        return window;
    }

    internal static string FreshFolder(string name)
    {
        var folder = Path.Combine(Folder, name);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        return folder;
    }

    internal static (byte R, byte G, byte B) PixelAt(ImagePixels pixels, int x, int y)
    {
        var i = (y * pixels.Width + x) * 4;
        return (pixels.Bgra[i + 2], pixels.Bgra[i + 1], pixels.Bgra[i]);
    }

    private static Color CenterOf(BitmapSource image, Rect rect)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0)
            .CopyPixels(new Int32Rect((int)(rect.X + rect.Width / 2), (int)(rect.Y + rect.Height / 2), 1, 1), pixel, 4, 0);
        return System.Windows.Media.Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    internal static BitmapSource Solid(int width, int height, Color color)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = 255;
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    internal static BitmapSource Halves(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                if (x < width / 2)
                    pixels[i + 2] = 255;
                else
                    pixels[i] = 255;
            }
        }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
    }

    /// <summary>Quadrado vermelho opaco no meio de um fundo transparente (20×20 vezes <paramref name="scale"/>).</summary>
    private static BitmapSource RedSquareOnTransparent(int scale = 1)
    {
        var side = 20 * scale;
        var pixels = new byte[side * side * 4];
        for (var y = 5 * scale; y < 15 * scale; y++)
        {
            for (var x = 5 * scale; x < 15 * scale; x++)
            {
                var i = (y * side + x) * 4;
                pixels[i + 2] = 255;
                pixels[i + 3] = 255;
            }
        }
        return BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
    }

    internal static byte[] EncodeJpeg(BitmapSource image, BitmapMetadata metadata)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(image, null, metadata, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
