using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Editor;
using Captura.Infrastructure;
using Captura.Output;
using Captura.Settings;
using static Captura.Tests.EditorPolishTests;
using static Captura.Tests.ViewerTests;

namespace Captura.Tests;

/// <summary>As correções que saíram da revisão do conselho (03/11/2026).</summary>
[Collection(WindowTests.Name)]
public class CouncilFixesTests
{
    [Fact]
    public void SafeFileReplacesWithoutLeavingTemporaryFiles()
    {
        var folder = FreshFolder("gravacao-segura");
        var file = Path.Combine(folder, "foto.jpg");
        SafeFile.WriteAllBytes(file, [1, 2, 3]);       // arquivo novo
        SafeFile.WriteAllBytes(file, [4, 5, 6, 7]);    // por cima do que existe
        Assert.Equal([4, 5, 6, 7], File.ReadAllBytes(file));
        Assert.Equal(["foto.jpg"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public void SettingsWithNullsAndBlanksStillLoad()
    {
        var settings = AppSettings.Parse("""{ "hotkeys": null, "saveFolder": "  ", "thumbnailSeconds": 999, "delaySeconds": 0 }""", out var rewrite);
        Assert.True(rewrite);
        Assert.Equal(AppPaths.DefaultSaveFolder, settings.SaveFolder);
        Assert.Equal(60, settings.ThumbnailSeconds);
        Assert.Equal(1, settings.DelaySeconds);
        Assert.Equal(["Ctrl+Shift+7"], settings.Hotkeys["scrollCapture"]);

        var partial = AppSettings.Parse("""{ "hotkeys": { "area": null, "ocr": ["Ctrl+Shift+4", null, ""] } }""", out _);
        Assert.Empty(partial.Hotkeys["area"]);
        Assert.Equal(["Ctrl+Shift+4"], partial.Hotkeys["ocr"]);
    }

    [Fact]
    public void ResizingACropOnlyResizesTheCrop()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorWindowTests.SampleImage(), null); // 1200×700
            document.Add(new RectangleAnnotation(new Rect(100, 100, 50, 20), Colors.Red, 3));
            document.SetCrop(new Capture.PixelRect(100, 100, 100, 50));
            document.Resize(1000, 500);                   // antes: a base inteira ia para 12.000 × 7.000
            Assert.Equal((1000, 500), (document.Pixels.Width, document.Pixels.Height));
            Assert.Equal(document.Pixels.Full, document.Crop);
            Assert.Equal(new Rect(0, 0, 500, 200), ((RectangleAnnotation)document.Annotations[0]).Rect);
            document.Undo();
            Assert.Equal((1200, 700), (document.Pixels.Width, document.Pixels.Height));
        });
    }

    [Fact]
    public void PixelationFollowsAdjustmentsOfTheBase()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(Solid(40, 40, Color.FromRgb(120, 120, 120)), null);
            document.Add(new PixelateAnnotation(new Rect(0, 0, 40, 40), 8));
            var before = Pixel(EditorRenderer.Render(document), 20, 20);
            document.ReplacePixels(new Adjustments(Brightness: -60).Apply(document.Pixels));
            var after = Pixel(EditorRenderer.Render(document), 20, 20);
            Assert.True(after.R < before.R - 20, $"a pixelização devia escurecer junto: {before} → {after}");
        });
    }

    [Fact]
    public void DrawingInsideTheSelectedHighlightDrawsAnotherOne()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                window.HandleKeyPress(Key.H, ModifierKeys.None);
                Drag(window.Surface, 100, 100, 400, 130);
                Assert.Equal(0, window.Surface.Selected);
                Drag(window.Surface, 200, 115, 500, 145);   // começa dentro do primeiro, que está selecionado
                Assert.Equal(2, window.Document.Annotations.Count);
                Assert.Equal(new Rect(100, 100, 300, 30), ((HighlightAnnotation)window.Document.Annotations[0]).Rect);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void PastedImageOnlyHasCornerHandlesAndTextShrinksBackwards()
    {
        Sta.Run(() =>
        {
            var image = new ImageAnnotation(new Rect(10, 10, 100, 50), Solid(4, 4, Colors.Red));
            Assert.Equal(4, AnnotationHandles.Of(image).Count);

            var text = new TextAnnotation(new Point(100, 100), "Texto", Colors.Red, 40);
            var topLeft = text.Bounds.TopLeft;
            var diagonal = text.Bounds.BottomRight - topLeft;
            // A alça "Aa" fica por fora do canto: as contas são do canto, deslocadas por ela.
            var offset = AnnotationHandles.ScaleOffset(text);
            var half = (TextAnnotation)AnnotationHandles.Drag(text, Handle.Scale, topLeft + diagonal * 0.5 + offset, shift: false, snap: 1);
            Assert.InRange(half.FontSize, 19.5, 20.5);
            var behind = (TextAnnotation)AnnotationHandles.Drag(text, Handle.Scale, topLeft - diagonal * 0.5 + offset, shift: false, snap: 1);
            Assert.Equal(6, behind.FontSize);              // antes, passar para trás do canto voltava a crescer
        });
    }

    [Fact]
    public void SwitchingImagesDoesNotDiscardAnEditMadeWhileLoading()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("troca-durante-edicao");
            var first = Path.Combine(folder, "1.png");
            var second = Path.Combine(folder, "2.png");
            File.WriteAllBytes(first, CaptureOutput.EncodePng(Solid(300, 200, Colors.SteelBlue)));
            File.WriteAllBytes(second, CaptureOutput.EncodePng(Solid(300, 200, Colors.Coral)));
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(first)));
            try
            {
                window.LoadFile(second);                    // a próxima imagem começa a abrir em segundo plano…
                window.HandleKeyPress(Key.A, ModifierKeys.None);
                Drag(window.Surface, 20, 20, 120, 80);      // …e a pessoa anota nesta enquanto isso
                WaitFor(() => window.HintBar.Visibility == Visibility.Visible);
                Assert.Equal(first, window.Document.Path);
                Assert.Single(window.Document.Annotations);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void MultiPageTiffKnowsItsPages()
    {
        Sta.Run(() =>
        {
            var file = Path.Combine(FreshFolder("tiff-paginas"), "exame.tif");
            var encoder = new TiffBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Solid(60, 40, Colors.White)));
            encoder.Frames.Add(BitmapFrame.Create(Solid(60, 40, Colors.Black)));
            using (var stream = File.Create(file))
                encoder.Save(stream);
            var loaded = ImageFiles.Load(file);
            Assert.Equal(2, loaded.Pages);
            var window = Offscreen(EditorWindow.Create(loaded));
            try
            {
                window.HandleKeyPress(Key.I, ModifierKeys.None);
                Assert.Contains(window.InfoRows.Children.OfType<TextBlock>(), t => t.Text.StartsWith("2 (o editor"));
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void FrameShadowDoesNotShowThroughTransparentParts()
    {
        Sta.Run(() =>
        {
            // Um anel azul opaco com o meio transparente.
            var pixels = new byte[100 * 100 * 4];
            for (var y = 0; y < 100; y++)
            {
                for (var x = 0; x < 100; x++)
                {
                    if (x is >= 10 and < 90 && y is >= 10 and < 90)
                        continue;
                    var i = (y * 100 + x) * 4;
                    pixels[i] = 200;
                    pixels[i + 3] = 255;
                }
            }
            var bitmap = BitmapSource.Create(100, 100, 96, 96, PixelFormats.Bgra32, null, pixels, 400);
            bitmap.Freeze();
            var document = new EditorDocument(bitmap, null);
            Assert.True(document.Pixels.HasAlpha);
            document.SetFrame(new FrameStyle(Background: 8, Shadow: 2)); // fundo branco, sombra forte
            var (x0, y0) = document.FrameInset;
            Assert.Equal(Colors.White, Pixel(EditorRenderer.Render(document), x0 + 50, y0 + 50));
        });
    }

    [Fact]
    public void HotkeyNoteWarnsAboutKeysTheEditorUsesAndKeepsTheConfirmation()
    {
        Sta.Run(() =>
        {
            var host = new SettingsHost(s => s.Hotkeys["area"].Contains("PrintScreen") ? ["PrintScreen"] : [], () => { }, true, _ => { }, _ => { });
            var window = SettingsWindow.CreateForTest(new AppSettings(), host);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            EditorWindowTests.Pump();
            try
            {
                var full = window.HotkeyBoxes.First(b => b.Action == "fullscreen").Box;
                full.StartRecording();
                full.Press(Key.E, ModifierKeys.Control);
                Assert.Contains("Atenção", window.Note);
                Assert.Contains("ajustes no editor", window.Note);
                Assert.Contains("borda amarela", window.Note); // o PrtSc recusado continua avisado, junto
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Color Pixel(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static void WaitFor(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > 5000)
                throw new TimeoutException("Não aconteceu a tempo");
            EditorWindowTests.Pump();
            Thread.Sleep(10);
        }
    }
}
