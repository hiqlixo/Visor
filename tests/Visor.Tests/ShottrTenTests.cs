using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Output;
using Visor.Settings;
using static Visor.Tests.EditorPolishTests;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>
/// O que veio do Shottr 1.10 (10/11/2026): a tela inteira só do monitor do mouse e reabrir uma captura com as
/// anotações editáveis (<see cref="EditSessions"/>).
/// </summary>
[Collection(WindowTests.Name)]
public class ShottrTenTests
{
    private static readonly Color Red = EditorPalette.Swatches[0];

    [Fact]
    public void FullScreenTakesOnlyTheMonitorUnderTheMouse()
    {
        // Principal de 1920 × 1080 e outro de 2560 × 1440 à esquerda, mais alto: a área virtual começa em negativo.
        var main = new MonitorInfo(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), true, 1.0);
        var left = new MonitorInfo(new PixelRect(-2560, -200, 2560, 1440), new PixelRect(-2560, -200, 2560, 1400), false, 1.5);
        var all = new PixelRect(-2560, -200, 4480, 1440);
        MonitorInfo[] monitors = [main, left];

        Assert.Equal(main.Bounds, Displays.FullScreenArea(monitors, all, 500, 500, allMonitors: false));
        Assert.Equal(left.Bounds, Displays.FullScreenArea(monitors, all, -100, -150, allMonitors: false));
        Assert.Equal(all, Displays.FullScreenArea(monitors, all, 500, 500, allMonitors: true));
        // Mouse num vão entre os monitores (acima do principal): fica o principal.
        Assert.Equal(main.Bounds, Displays.FullScreenArea(monitors, all, 100, -150, allMonitors: false));
        // Um monitor só: a tela inteira de sempre.
        Assert.Equal(main.Bounds, Displays.FullScreenArea([main], main.Bounds, 500, 500, allMonitors: false));
    }

    [Fact]
    public void SettingsFromBeforeGetTheNewOptions()
    {
        var settings = AppSettings.Parse("""{ "copyToClipboard": true }""", out var rewrite);
        Assert.False(settings.FullScreenAllMonitors);
        Assert.True(settings.KeepEdits);
        Assert.True(rewrite);
        var json = settings.ToJson();
        Assert.Contains("\"fullScreenAllMonitors\": false", json);
        Assert.Contains("\"keepEdits\": true", json);
    }

    [Fact]
    public void EveryKindOfAnnotationComesBackAsItWas()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("edicoes-todas");
            var file = Capture(folder, "todas.png");
            using var edits = UseEdits(folder);
            var pasted = EditorWindowTests.SampleImage();
            var pastedSmall = new CroppedBitmap(pasted, new Int32Rect(800, 100, 200, 120));
            pastedSmall.Freeze();
            Annotation[] annotations =
            [
                new ArrowAnnotation(new Point(10.5, 20.25), new Point(300, 200), Red, 5, new Point(150, 40), BothEnds: true),
                new ArrowAnnotation(new Point(30, 30), new Point(90, 30), EditorPalette.Swatches[3], 3),
                new LineAnnotation(new Point(1, 2), new Point(3, 4), Colors.Black, 8),
                new MeasureAnnotation(new Point(40, 90), new Point(340, 90), EditorPalette.Swatches[3], 5),
                new RectangleAnnotation(new Rect(40, 50, 120, 80), Red, 5, ShapeFill.Translucent),
                new EllipseAnnotation(new Rect(400, 100, 90, 60), Colors.White, 3),
                new HighlightAnnotation(new Rect(40, 300, 400, 30), EditorPalette.Swatches[1]),
                new PixelateAnnotation(new Rect(500, 300, 100, 40), 12, TextOnly: true),
                new BlurAnnotation(new Rect(600, 400, 80, 80), 8),
                new EraseAnnotation(new Rect(700, 500, 50, 20)),
                new ImageAnnotation(new Rect(100, 400, 200, 120), pastedSmall),
                new CounterAnnotation(new Point(600, 600), 3, EditorPalette.Swatches[2], 15),
                new SpotlightAnnotation(new Rect(820, 120, 300, 180), 2),
                new MagnifierAnnotation(new Rect(300, 700, 120, 120), EditorPalette.Swatches[3], 0),
                PointerAnnotation.At(new Point(320, 240), PointerLook.Click, EditorPalette.Swatches[3], 2),
                new FreehandAnnotation([new Point(5, 5), new Point(6.5, 9), new Point(20, 12)], Red, 5),
                new TextAnnotation(new Point(50, 620), "Ação: \"conferir\"\nlinha 2", Colors.White, 26, TextLook.Box, "Georgia", Bold: false),
            ];
            // Base girada (não é a do arquivo), recortada e com moldura.
            var turned = ImagePixels.From(EditorWindowTests.SampleImage()).Rotate(clockwise: true);
            var snapshot = new EditSnapshot(turned, annotations, new PixelRect(10, 20, 600, 900), new FrameStyle(Background: 4, Margin: 2, Corners: 0, Shadow: 2, Ratio: 3));

            EditSessions.Remember(file, snapshot, fileMatches: false);
            Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
            var found = EditSessions.Find(file);

            Assert.NotNull(found);
            var (back, matches) = found.Value;
            Assert.False(matches);
            Assert.Equal(snapshot.Crop, back.Crop);
            Assert.Equal(snapshot.Frame, back.Frame);
            Assert.Equal(turned.Width, back.Pixels.Width);
            Assert.Equal(turned.Height, back.Pixels.Height);
            Assert.True(SameColors(turned.Bgra, back.Pixels.Bgra), "a base volta pixel a pixel");
            Assert.Equal(annotations.Length, back.Annotations.Count);
            for (var i = 0; i < annotations.Length; i++)
            {
                switch (annotations[i], back.Annotations[i])
                {
                    case (FreehandAnnotation a, FreehandAnnotation b):
                        Assert.Equal(a.Points, b.Points);
                        var none = Array.Empty<Point>();
                        Assert.Equal(a with { Points = none }, b with { Points = none });
                        break;
                    case (ImageAnnotation a, ImageAnnotation b):
                        Assert.Equal(a.Rect, b.Rect);
                        Assert.Equal((a.Image.PixelWidth, a.Image.PixelHeight), (b.Image.PixelWidth, b.Image.PixelHeight));
                        Assert.True(SameColors(Bgra(a.Image), Bgra(b.Image)), "a imagem colada volta igual");
                        break;
                    default:
                        Assert.Equal(annotations[i], back.Annotations[i]);
                        break;
                }
            }
        });
    }

    [Fact]
    public void AFileChangedElsewhereLosesItsEdit()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("edicoes-mudou");
            var file = Capture(folder, "mudou.png");
            using var edits = UseEdits(folder);
            var pixels = ImagePixels.From(EditorWindowTests.SampleImage());
            EditSessions.Remember(file, new EditSnapshot(pixels, [new CounterAnnotation(new Point(50, 50), 1, Red, 15)], pixels.Full, null), false);
            Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
            Assert.NotNull(EditSessions.Find(file));

            // Outro programa grava por cima: a edição guardada não serve mais e sai da pasta.
            File.WriteAllBytes(file, CaptureOutput.EncodePng(new CroppedBitmap(EditorWindowTests.SampleImage(), new Int32Rect(0, 0, 300, 200))));
            Assert.Null(EditSessions.Find(file));
            Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
            Assert.Empty(Directory.GetDirectories(edits.Folder));
        });
    }

    [Fact]
    public void OnlyTheNewestEditsStayAndDeletedCapturesLeave()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("edicoes-limite");
            using var edits = UseEdits(folder);
            var small = new CroppedBitmap(EditorWindowTests.SampleImage(), new Int32Rect(0, 0, 40, 30));
            small.Freeze();
            var pixels = ImagePixels.From(small);
            var files = new List<string>();
            for (var i = 0; i < EditSessions.Keep + 3; i++)
            {
                var file = Path.Combine(folder, $"captura {i:00}.png");
                File.WriteAllBytes(file, CaptureOutput.EncodePng(small));
                files.Add(file);
                EditSessions.Remember(file, new EditSnapshot(pixels, [new CounterAnnotation(new Point(10, 10), i, Red, 11)], pixels.Full, null), false);
                Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
            }
            Assert.Equal(EditSessions.Keep, Directory.GetDirectories(edits.Folder).Length);
            Assert.Null(EditSessions.Find(files[0])); // as mais antigas saíram
            Assert.NotNull(EditSessions.Find(files[^1]));

            // A captura foi apagada: na próxima gravação, a edição dela também sai.
            File.Delete(files[^1]);
            EditSessions.Remember(files[^2], new EditSnapshot(pixels, [new CounterAnnotation(new Point(10, 10), 99, Red, 11)], pixels.Full, null), false);
            Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
            Assert.Equal(EditSessions.Keep - 1, Directory.GetDirectories(edits.Folder).Length);
        });
    }

    [Fact]
    public void ReopeningACaptureBringsItsAnnotationsBackEditable()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("edicoes-editor");
            var file = Capture(folder, "Captura reabrir.png");
            using var edits = UseEdits(folder);
            var copied = FakeClipboard(out var restoreClipboard);
            try
            {
                // Desenha uma seta e fecha: o padrão copia a imagem editada, e o arquivo continua sem a seta.
                var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
                Assert.True(window.IsCapture);
                Drag(window.Surface, 100, 450, 400, 450);
                window.Close();
                EditorWindowTests.Pump();
                Assert.False(window.IsVisible);
                Assert.Single(copied);
                Assert.NotEqual(Red, PixelOf(ImageFiles.Load(file).Pixels, 250, 450));
                Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));

                // Reabrir o arquivo traz a seta como anotação, sem nada por salvar; Ctrl+Z mostra a captura sem ela.
                window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
                var arrow = Assert.IsType<ArrowAnnotation>(Assert.Single(window.Document.Annotations));
                Assert.Equal(new Point(100, 450), arrow.From);
                Assert.False(window.HasUnsavedChanges);
                Assert.Equal(Red, PixelOf(EditorRenderer.Render(window.Document), 250, 450));
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Assert.Empty(window.Document.Annotations);
                Assert.True(window.HasUnsavedChanges);

                // Fechar assim (sem anotações) esquece a edição: a próxima vez abre o arquivo como ele é.
                window.Close();
                EditorWindowTests.Pump();
                Assert.False(window.IsVisible);
                Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
                Assert.Null(EditSessions.Find(file));
                window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
                Assert.Empty(window.Document.Annotations);
                window.CloseWithoutSaving();
                EditorWindowTests.Pump();
            }
            finally
            {
                restoreClipboard();
            }
        });
    }

    [Fact]
    public void CopyAndSaveStillReopensWithTheArrowEditable()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("edicoes-salvar");
            var file = Capture(folder, "Captura salvar.png");
            using var edits = UseEdits(folder);
            var copied = FakeClipboard(out var restoreClipboard);
            EditorWindow.CloseAction = AppSettings.CloseCopyAndSave;
            try
            {
                var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
                Drag(window.Surface, 100, 450, 400, 450);
                window.Close();
                EditorWindowTests.Pump();
                Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
                Assert.Equal(Red, PixelOf(ImageFiles.Load(file).Pixels, 250, 450)); // o arquivo tem a seta gravada

                // Reabrindo, a base é a captura limpa e a seta continua móvel; o arquivo já é esta versão.
                window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
                Assert.Single(window.Document.Annotations);
                Assert.NotEqual(Red, PixelOf(window.Document.Pixels, 250, 450));
                Assert.False(window.HasUnsavedChanges);

                // Fora da pasta das capturas (aqui, outra pasta temporária) não guarda nada, nem depois de copiar.
                var photo = Capture(FreshFolder("edicoes-foto"), "foto.png");
                window.CloseWithoutSaving();
                EditorWindowTests.Pump();
                var other = Offscreen(EditorWindow.Create(ImageFiles.Load(photo)));
                other.HandleKeyPress(Key.R, ModifierKeys.Control);
                other.HandleKeyPress(Key.C, ModifierKeys.Control);
                other.CloseWithoutSaving();
                EditorWindowTests.Pump();
                Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
                Assert.Null(EditSessions.Find(photo));
            }
            finally
            {
                EditorWindow.CloseAction = AppSettings.CloseCopy;
                restoreClipboard();
            }
        });
    }

    /// <summary>Uma captura de mentira gravada na pasta.</summary>
    internal static string Capture(string folder, string name)
    {
        var file = Path.Combine(folder, name);
        File.WriteAllBytes(file, CaptureOutput.EncodePng(EditorWindowTests.SampleImage()));
        return file;
    }

    /// <summary>
    /// Liga as edições guardadas numa pasta de teste, com <paramref name="captures"/> como a pasta das capturas
    /// (só elas guardam edição); desfaz no fim.
    /// </summary>
    internal static EditsScope UseEdits(string captures)
    {
        var folder = Path.Combine(Path.GetDirectoryName(captures)!, Path.GetFileName(captures) + "-dados");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var scope = new EditsScope(folder, EditSessions.Folder, EditorWindow.SaveFolder);
        EditSessions.Folder = folder;
        EditorWindow.SaveFolder = captures;
        return scope;
    }

    internal sealed record EditsScope(string Folder, string? PreviousFolder, string PreviousSaveFolder) : IDisposable
    {
        public void Dispose()
        {
            EditSessions.Flush(TimeSpan.FromSeconds(20));
            EditSessions.Folder = PreviousFolder;
            EditorWindow.SaveFolder = PreviousSaveFolder;
        }
    }

    /// <summary>Troca o "copiar imagem" do editor por uma lista (só para a thread deste teste).</summary>
    private static List<BitmapSource> FakeClipboard(out Action restore)
    {
        var copied = new List<BitmapSource>();
        var original = EditorWindow.SetClipboardImage;
        var thread = Environment.CurrentManagedThreadId;
        EditorWindow.SetClipboardImage = (image, png) =>
        {
            if (Environment.CurrentManagedThreadId == thread)
                copied.Add(image);
            else
                original(image, png);
        };
        restore = () => EditorWindow.SetClipboardImage = original;
        return copied;
    }

    private static Color PixelOf(ImagePixels pixels, int x, int y)
    {
        var i = (y * pixels.Width + x) * 4;
        return Color.FromRgb(pixels.Bgra[i + 2], pixels.Bgra[i + 1], pixels.Bgra[i]);
    }

    private static Color PixelOf(BitmapSource image, int x, int y) => PixelOf(ImagePixels.From(image), x, y);

    private static byte[] Bgra(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var data = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(data, converted.PixelWidth * 4, 0);
        return data;
    }

    /// <summary>Mesmas cores (o 4º byte de uma imagem sem transparência é lixo e fica de fora).</summary>
    private static bool SameColors(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            return false;
        for (var i = 0; i < a.Length; i += 4)
        {
            if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2])
                return false;
        }
        return true;
    }
}
