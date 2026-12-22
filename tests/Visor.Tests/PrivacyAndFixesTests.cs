using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Annotating;
using Visor.Board;
using Visor.Capture;
using Visor.Editor;
using Visor.Output;
using Visor.Settings;
using static Visor.Tests.EditorPolishTests;
using static Visor.Tests.ShottrTenTests;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>2.9.0: o que foi escondido não sai em nenhum arquivo, e os defeitos achados na avaliação da 2.7.0.</summary>
[Collection(WindowTests.Name)]
public class PrivacyAndFixesTests
{
    private static readonly Color Black = RedactAnnotation.DefaultColor;

    private static Color PixelOf(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static void AllBlack(BitmapSource image, Int32Rect area)
    {
        var pixels = new byte[area.Width * area.Height * 4];
        new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0).CopyPixels(area, pixels, area.Width * 4, 0);
        for (var i = 0; i < pixels.Length; i += 4)
            Assert.Equal((0, 0, 0), (pixels[i], pixels[i + 1], pixels[i + 2]));
    }

    private static Action FakeCopy()
    {
        var (image, version) = (EditorWindow.SetClipboardImage, EditorWindow.ClipboardVersion);
        EditorWindow.SetClipboardImage = (_, _) => { };
        EditorWindow.ClipboardVersion = () => 1;
        return () =>
        {
            (EditorWindow.SetClipboardImage, EditorWindow.ClipboardVersion) = (image, version);
            AnnotationClipboard.Forget();
        };
    }

    [Fact]
    public void OldSettingsStartSavingOnCloseOnce()
    {
        // O "copy" de um arquivo de antes era o de fábrica: muda uma vez, com aviso.
        var old = AppSettings.Parse("""{ "saveFolder": "C:\\Capturas", "editorClose": "copy" }""", out var rewrite);
        Assert.True(rewrite);
        Assert.Equal(AppSettings.CloseCopyAndSave, old.EditorClose);
        Assert.True(old.CloseActionChanged);
        Assert.DoesNotContain("closeActionChanged", old.ToJson());

        // Escolhido de novo depois disso, fica.
        old.EditorClose = AppSettings.CloseCopy;
        var chosen = AppSettings.Parse(old.ToJson(), out rewrite);
        Assert.False(rewrite);
        Assert.Equal(AppSettings.CloseCopy, chosen.EditorClose);
        Assert.False(chosen.CloseActionChanged);

        // Quem pedia para perguntar continua com a pergunta.
        Assert.Equal(AppSettings.CloseAsk, AppSettings.Parse("""{ "editorClose": "ask" }""", out _).EditorClose);
    }

    [Fact]
    public void ABrokenSettingsFileKeepsACopy()
    {
        var file = Path.Combine(FreshFolder("settings-defeito"), "settings.json");
        File.WriteAllText(file, "{ isto não é json");
        var copy = AppSettings.KeepCopy(file);
        Assert.Equal(file + ".bak", copy);
        Assert.Equal("{ isto não é json", File.ReadAllText(copy!));
        Assert.Null(AppSettings.KeepCopy(Path.Combine(Path.GetDirectoryName(file)!, "não-existe.json")));
    }

    [Fact]
    public void ClosingSavesAlsoWhatWasOnlyCopiedAndNothingElse() => Sta.Run(() =>
    {
        var folder = FreshFolder("fechar-gravando");
        var file = ShottrTenTests.Capture(folder, "Captura copiada.png");
        var restore = FakeCopy();
        EditorWindow.CloseAction = AppSettings.CloseCopyAndSave;
        try
        {
            // Esconder, Ctrl+C e fechar: a cópia não bastava, e o arquivo ficava com o original.
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            window.HandleKeyPress(Key.P, ModifierKeys.None);
            Drag(window.Surface, 40, 100, 600, 130);
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            Assert.False(window.HasUnsavedChanges);
            window.Close();
            EditorWindowTests.Pump();
            Assert.False(window.IsVisible);
            AllBlack(ImageFiles.Load(file).Pixels.Bitmap, new Int32Rect(40, 100, 560, 30));

            // Só abrir e fechar não regrava.
            var stamp = File.GetLastWriteTimeUtc(file);
            window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            window.Close();
            EditorWindowTests.Pump();
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));

            // Descartar depois de copiar também não.
            window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            Drag(window.Surface, 100, 450, 400, 450);
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            window.CloseWithoutSaving();
            EditorWindowTests.Pump();
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
        }
        finally
        {
            EditorWindow.CloseAction = AppSettings.CloseCopy;
            restore();
        }
    });

    [Fact]
    public void TheHideToolStartsWithASolidBar() => Sta.Run(() =>
    {
        var folder = FreshFolder("tarja");
        var file = ShottrTenTests.Capture(folder, "Captura tarja.png");
        using var edits = UseEdits(folder);
        var restore = FakeCopy();
        try
        {
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            var document = window.Document;
            window.HandleKeyPress(Key.P, ModifierKeys.None);
            Assert.Equal(HideMode.Solid, window.Surface.HideMode);
            var color = window.Surface.Color;
            Drag(window.Surface, 40.4, 100.4, 600.3, 130.3);
            var bar = Assert.IsType<RedactAnnotation>(Assert.Single(document.Annotations));
            Assert.Equal(Black, bar.Color);
            Assert.Equal(color, window.Surface.Color); // o preto da tarja não vira a cor das setas
            // Pixels inteiros: nem a borda deixa o original aparecer.
            AllBlack(EditorRenderer.Render(document), new Int32Rect(40, 100, 561, 31));
            EditorWindowTests.SaveWindow(window, "editor-tarja.png");

            // Troca de modo na selecionada, ida e volta, no mesmo lugar.
            window.SetHideMode(HideMode.Blur);
            Assert.Equal(bar.Rect, Assert.IsType<BlurAnnotation>(document.Annotations[0]).Rect);
            window.SetHideMode(HideMode.Pixelate);
            Assert.Equal(bar.Rect, Assert.IsType<PixelateAnnotation>(document.Annotations[0]).Rect);
            window.SetHideMode(HideMode.Solid);
            Assert.Equal(bar, document.Annotations[0]);

            // A edição guardada traz a tarja de volta, móvel.
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            window.Close();
            EditorWindowTests.Pump();
            Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
            var saved = EditSessions.Find(file);
            Assert.Equal(bar, Assert.Single(saved!.Value.Snapshot.Annotations));
        }
        finally
        {
            restore();
        }
    });

    [Fact]
    public void ABarAlsoCoversAnImagePastedOverTheEdge() => Sta.Run(() =>
    {
        var white = new byte[200 * 100 * 4];
        Array.Fill(white, (byte)255);
        var pasted = BitmapSource.Create(200, 100, 96, 96, PixelFormats.Bgr32, null, white, 200 * 4);
        pasted.Freeze();
        var document = new EditorDocument(EditorWindowTests.SampleImage(), null);
        document.Add(new ImageAnnotation(new Rect(1100, 200, 200, 100), pasted)); // 100 px para fora: a tela cresce
        document.Add(new RedactAnnotation(new Rect(1150, 220, 140, 40), Black));
        var extent = document.Extent;
        Assert.True(extent.Right > 1300);
        AllBlack(EditorRenderer.Render(document), new Int32Rect(1150 - extent.X, 220 - extent.Y, 140, 40));
    });

    [Fact]
    public void WhatWasHiddenGoesToTheBoardInsideThePicture() => Sta.Run(() =>
    {
        var image = ImagePixels.From(EditorWindowTests.SampleImage());
        var crop = new PixelRect(0, 50, 1200, 600);
        var under = new TextAnnotation(new Point(100, 110), "segredo", Colors.Red, 26, TextLook.Plain);
        var bar = new RedactAnnotation(new Rect(40, 100, 560, 60), Black);
        var arrow = new ArrowAnnotation(new Point(700, 500), new Point(900, 560), Colors.Red, 5);
        var over = new RectangleAnnotation(new Rect(300, 90, 50, 50), Colors.Red, 3); // por cima da tarja: solto
        var items = AnnotationClipboard.ForBoardWithImage(image, crop, [under, arrow, bar, over]);

        Assert.Equal(3, items.Count);
        var picture = Assert.IsType<ImageAnnotation>(items[0]);
        Assert.Equal(new Rect(0, 50, 1200, 600), picture.Rect);
        AllBlack(picture.Image, new Int32Rect(40, 50, 560, 60));
        Assert.Equal(PixelOf(image.Bitmap, 900, 200), PixelOf(picture.Image, 900, 150)); // o resto igual
        Assert.Equal(arrow, items[1]);
        Assert.Equal(over, items[2]);

        // Pixelizar, desfocar e apagar também vão nos pixels, sem remendo solto.
        foreach (var hidden in new Annotation[] { new PixelateAnnotation(bar.Rect, 12), new BlurAnnotation(bar.Rect, 8), new EraseAnnotation(bar.Rect) })
        {
            var alone = Assert.IsType<ImageAnnotation>(Assert.Single(AnnotationClipboard.ForBoardWithImage(image, crop, [hidden])));
            Assert.Equal(1200, alone.Image.PixelWidth);
        }

        // Copiada sozinha para o quadro, a tarja é um retângulo cheio.
        var copy = Assert.IsType<RectangleAnnotation>(Assert.Single(AnnotationClipboard.ForBoard([bar], image)));
        Assert.Equal((bar.Rect, Black, ShapeFill.Solid), (copy.Rect, copy.Color, copy.Fill));
    });

    [Fact]
    public void ABusyClipboardShowsTheTextAndTriesAgain()
    {
        var (set, ask) = (ClipboardText.Set, ClipboardText.AskRetry);
        try
        {
            int tries = 0, asked = 0;
            string? copied = null;
            ClipboardText.Set = text =>
            {
                if (++tries < 3)
                    throw new COMException("OpenClipboard", unchecked((int)0x800401D0));
                copied = text;
            };
            ClipboardText.AskRetry = text =>
            {
                Assert.Equal("texto lido", text);
                asked++;
                return true;
            };
            Assert.True(ClipboardText.Copy("texto lido"));
            Assert.Equal(("texto lido", 2), (copied, asked));

            tries = 0;
            ClipboardText.AskRetry = _ => false;
            Assert.False(ClipboardText.Copy("texto lido"));
            Assert.Equal(1, tries);
            Assert.Equal(600, ClipboardText.Preview(new string('a', 5000)).Length);
        }
        finally
        {
            (ClipboardText.Set, ClipboardText.AskRetry) = (set, ask);
        }
    }

    [Fact]
    public void CopyingWithoutASelectionDoesNotTalkAboutOne() => Sta.Run(() =>
    {
        var restore = FakeCopy();
        var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
        try
        {
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            Assert.DoesNotContain("selecionada", window.HintText.Text);
            Drag(window.Surface, 100, 450, 400, 450);
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            Assert.Contains("selecionada", window.HintText.Text);
        }
        finally
        {
            window.CloseWithoutSaving();
            restore();
        }
    });

    [Fact]
    public void AFileOpenInAnotherEditorIsNotOpenedTwice() => Sta.Run(() =>
    {
        var folder = FreshFolder("duas-janelas");
        var first = ShottrTenTests.Capture(folder, "a.png");
        var second = ShottrTenTests.Capture(folder, "b.png");
        var third = ShottrTenTests.Capture(folder, "c.png");
        var (editors, ask, batch) = (EditorWindow.OpenEditors, EditorWindow.AskManyDropped, EditorWindow.SendToBatch);
        var one = Offscreen(EditorWindow.Create(ImageFiles.Load(first)));
        var two = Offscreen(EditorWindow.Create(ImageFiles.Load(second)));
        EditorWindow.OpenEditors = () => [one, two];
        try
        {
            one.Navigate(1); // a seguinte está na outra janela
            EditorWindowTests.Pump();
            Assert.Equal(first, one.Document.Path);
            Assert.Contains("b.png", two.HintText.Text);

            one.OpenDropped([second]);
            EditorWindowTests.Pump();
            Assert.Equal(first, one.Document.Path);

            // Várias soltas: pergunta; no lote vão todas, e "só a primeira" abre aqui.
            string[]? sent = null;
            EditorWindow.SendToBatch = files => sent = files;
            EditorWindow.AskManyDropped = (_, count) => count == 2 ? MessageBoxResult.Yes : MessageBoxResult.Cancel;
            one.OpenDropped([third, second]);
            Assert.Equal([third, second], sent!);
            Assert.Equal(first, one.Document.Path);
            EditorWindow.AskManyDropped = (_, _) => MessageBoxResult.No;
            one.OpenDropped([third, second]);
            PumpUntil(() => one.Document.Path == third);
            Assert.Equal(third, one.Document.Path);
        }
        finally
        {
            (EditorWindow.OpenEditors, EditorWindow.AskManyDropped, EditorWindow.SendToBatch) = (editors, ask, batch);
            one.CloseWithoutSaving();
            two.CloseWithoutSaving();
        }
    });

    [Fact]
    public void TheBoardPenIsSmoothedLikeTheEditors() => Sta.Run(() =>
    {
        var smoothing = EditorCanvas.PenSmoothing;
        try
        {
            double Height(int level)
            {
                EditorCanvas.PenSmoothing = level;
                var canvas = new BoardCanvas(new BoardDocument()) { Tool = BoardTool.Pen };
                canvas.Measure(new Size(800, 600));
                canvas.Arrange(new Rect(0, 0, 800, 600));
                canvas.PointerDown(new Point(100, 100));
                for (var i = 1; i <= 40; i++)
                    canvas.PointerMove(new Point(100 + i * 5, 100 + (i % 2) * 12)); // a mão tremendo
                canvas.PointerUp(new Point(305, 106));
                var stroke = Assert.IsType<FreehandAnnotation>(Assert.Single(canvas.Document.Items));
                Assert.Equal(new Point(305, 106), stroke.Points[^1]); // termina onde o mouse parou
                // Sem as pontas, que ficam onde o mouse estava.
                var middle = stroke.Points.Where(p => p.X is > 130 and < 270).ToList();
                return middle.Count == 0 ? 0 : middle.Max(p => p.Y) - middle.Min(p => p.Y);
            }
            Assert.Equal(12, Height(0), 6);
            Assert.True(Height(2) < 6, "o tremido continua");
        }
        finally
        {
            EditorCanvas.PenSmoothing = smoothing;
        }
    });

    [Theory]
    [InlineData(0, 1)]
    [InlineData(4L * 1024 * 1024, 1)]
    [InlineData(20L * 1024 * 1024, 5)]
    [InlineData(900L * 1024 * 1024, 30)]
    public void BigBoardsSaveLessOften(long bytes, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), BoardWindow.SaveDelay(bytes));

    [Fact]
    public void SavingABigGifShowsProgressAndCanBeCanceled() => Sta.Run(() =>
    {
        var folder = FreshFolder("gif-andamento");
        var file = Path.Combine(folder, "grande.gif");
        var frames = Enumerable.Range(0, 6).Select(i =>
        {
            var bgra = new byte[64 * 48 * 4];
            Array.Fill(bgra, (byte)(40 * i));
            return ImagePixels.FromBgra(bgra, 64, 48, hasAlpha: false);
        }).ToList();
        var animation = GifAnimation.FromFrames(frames, [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(100), 6)]);
        var document = new EditorDocument(animation.Frame(0), null, null, animation);
        File.WriteAllBytes(file, EditorWindow.EncodeGif(document));

        var from = EditorWindow.GifProgressFrom;
        EditorWindow.GifProgressFrom = 0;
        var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
        try
        {
            window.Pause();
            window.Document.Add(new RectangleAnnotation(new Rect(5, 5, 20, 20), Colors.Red, 3, ShapeFill.Solid));
            var before = File.ReadAllBytes(file);

            // Cancelado no 2º quadro: o arquivo fica como estava, e a edição continua por salvar.
            var seen = 0;
            GifProgressDialog.FrameDone = (dialog, i) =>
            {
                seen++;
                if (i == 1)
                    dialog.Cancel();
            };
            window.HandleKeyPress(Key.S, ModifierKeys.Control);
            Assert.Equal(2, seen);
            Assert.Equal(before, File.ReadAllBytes(file));
            Assert.True(window.HasUnsavedChanges);

            // Até o fim: o mesmo GIF de antes, montado de outro jeito.
            GifProgressDialog.FrameDone = null;
            window.HandleKeyPress(Key.S, ModifierKeys.Control);
            Assert.False(window.HasUnsavedChanges);
            Assert.Equal(EditorWindow.EncodeGif(window.Document), File.ReadAllBytes(file));
        }
        finally
        {
            GifProgressDialog.FrameDone = null;
            EditorWindow.GifProgressFrom = from;
            window.CloseWithoutSaving();
        }
    });

    [Fact]
    public void OldTemporaryCapturesAreRemoved()
    {
        var folder = FreshFolder("temporarios");
        var now = DateTime.UtcNow;
        var old = Path.Combine(folder, "antiga.png");
        var recent = Path.Combine(folder, "nova.png");
        var kept = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "outra")).FullName, "antiga.png");
        foreach (var file in new[] { old, recent, kept })
            File.WriteAllBytes(file, [1]);
        File.SetLastWriteTimeUtc(old, now.AddDays(-3));
        File.SetLastWriteTimeUtc(kept, now.AddDays(-3));

        Assert.Equal(1, TempCaptures.Clean(folder, now));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(kept));
        Assert.Equal(0, TempCaptures.Clean(Path.Combine(folder, "não-existe"), now));
    }
}
