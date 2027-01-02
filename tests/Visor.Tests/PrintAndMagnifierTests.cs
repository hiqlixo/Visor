using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Editor;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>Pedidos de 23/11/2026 (1.6.5): lupa e imprimir no editor; "Fixar na tela" e a alça de arrastar saem da barra.</summary>
[Collection(WindowTests.Name)]
public class PrintAndMagnifierTests
{
    /// <summary>100 × 100: preto até a coluna 44, branco da 45 em diante.</summary>
    private static BitmapSource Halves()
    {
        const int size = 100;
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var v = (byte)(x < 45 ? 0 : 255);
                var i = (y * size + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (v, v, v, 255);
            }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgr32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color PixelOf(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    [Fact]
    public void MagnifierEnlargesWhatIsUnderItsCenter()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(Halves(), null);
            // Centro em (50, 50), 2×: o pixel 42 da lupa mostra o 46 da imagem (branco), e o de fora continua preto.
            document.Add(new MagnifierAnnotation(new Rect(30, 30, 40, 40), EditorPalette.Swatches[0], Level: 1));
            var result = EditorRenderer.Render(document);
            Assert.Equal(2, ((MagnifierAnnotation)document.Annotations[0]).Zoom);
            Assert.True(PixelOf(result, 42, 50).R > 200, "dentro da lupa, ampliado: branco");
            Assert.Equal(Colors.Black, PixelOf(result, 20, 50));
            Assert.Equal(Colors.Black, PixelOf(result, 42, 20)); // acima da lupa, a imagem como era
            var border = PixelOf(result, 50, 30);
            Assert.True(border.R > 180 && border.G < 120, $"borda na cor da barra: {border}");
        });
    }

    [Fact]
    public void MagnifierToolDrawsARoundLensWithTheBarZoom()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(Halves(), null);
            var canvas = new EditorCanvas(document) { Tool = EditorTool.Magnifier, SizeLevel = 2 };
            EditorPolishTests.Drag(canvas, 10, 10, 70, 40);
            var lens = Assert.IsType<MagnifierAnnotation>(Assert.Single(document.Annotations));
            Assert.Equal(lens.Rect.Width, lens.Rect.Height); // sempre redonda
            Assert.Equal(3, lens.Zoom);
            Assert.False(lens.GrowsCanvas);
            // Pelos cantos, continua redonda.
            var bigger = (MagnifierAnnotation)AnnotationHandles.Drag(lens, Handle.BottomRight, new Point(lens.Rect.Right + 30, lens.Rect.Bottom + 5), shift: false, snap: 4);
            Assert.Equal(bigger.Rect.Width, bigger.Rect.Height, 3);
            Assert.All(AnnotationHandles.Of(lens), h => Assert.True(h.Kind is Handle.TopLeft or Handle.TopRight or Handle.BottomLeft or Handle.BottomRight));
            Assert.Equal("magnifier", EditorShortcuts.Tools[^3].Id); // o ponteiro (U, 2.5.0) e a régua (G, 2.16.0) vieram depois
            Assert.Equal(["M"], EditorShortcuts.Defaults()["magnifier"]);
        });
    }

    [Fact]
    public void PrintFitsTheImageInsideTheMarginWithoutEnlarging()
    {
        // Carta deitada (11 × 8,5 polegadas): um print de 2560 × 1440 reduz para caber, centralizado.
        var wide = ImagePrinting.Fit(2560, 1440, 1056, 816);
        Assert.Equal(1056 - 2 * ImagePrinting.Margin, wide.Width, 3);
        Assert.Equal(wide.Width * 1440 / 2560, wide.Height, 3);
        Assert.Equal((816 - wide.Height) / 2, wide.Y, 3);
        // Pequena: fica do tamanho que tem, no meio da página.
        Assert.Equal(new Rect(308, 478, 200, 100), ImagePrinting.Fit(200, 100, 816, 1056));
    }

    [Fact]
    public void PrintSendsTheEditedImageAndThePinAndDragButtonsAreGone()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            Assert.Null(window.FindName("PinButton"));
            Assert.Null(window.FindName("DragButton"));
            Assert.NotNull(window.FindName("PrintButton"));
            window.Surface.Tool = EditorTool.Rectangle;
            EditorPolishTests.Drag(window.Surface, 100, 100, 300, 200);
            var printed = new List<(BitmapSource Image, string Title)>();
            var original = EditorWindow.Print;
            EditorWindow.Print = (image, title) =>
            {
                printed.Add((image, title));
                return true;
            };
            try
            {
                Assert.True(window.HandleKeyPress(Key.P, ModifierKeys.Control));
                window.PrintImage();
            }
            finally
            {
                EditorWindow.Print = original;
            }
            Assert.Equal(2, printed.Count);
            var (sent, _) = printed[0];
            var expected = EditorRenderer.Render(window.Document);
            Assert.Equal((expected.PixelWidth, expected.PixelHeight), (sent.PixelWidth, sent.PixelHeight));
            Assert.Equal(PixelOf(expected, 100, 150), PixelOf(sent, 100, 150)); // com o retângulo
            Assert.NotEqual(PixelOf(EditorWindowTests.SampleImage(), 100, 150), PixelOf(sent, 100, 150));
            Assert.True(window.HasUnsavedChanges, "imprimir não conta como salvar");
            window.CloseWithoutSaving();
        });
    }
}
