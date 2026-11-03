using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;
using Captura.Editor;
using Captura.Output;

namespace Captura.Tests;

public class EraserTests
{
    /// <summary>Imagem 10×6 a partir de uma função de cor (0xRRGGBB) por pixel.</summary>
    private static byte[] Image(Func<int, int, uint> color)
    {
        var pixels = new byte[10 * 6 * 4];
        for (var y = 0; y < 6; y++)
        {
            for (var x = 0; x < 10; x++)
            {
                var c = color(x, y);
                var i = (y * 10 + x) * 4;
                pixels[i] = (byte)c;
                pixels[i + 1] = (byte)(c >> 8);
                pixels[i + 2] = (byte)(c >> 16);
            }
        }
        return pixels;
    }

    private static uint At(byte[] pixels, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return (uint)(pixels[i] | pixels[i + 1] << 8 | pixels[i + 2] << 16);
    }

    [Fact]
    public void TextOnAPlainBackgroundBecomesTheBackground()
    {
        // Fundo branco com "letras" pretas espalhadas, inclusive na borda da região.
        var source = Image((x, y) => (x + y) % 4 == 0 ? 0x000000u : 0xFFFFFFu);
        var output = Eraser.Fill(source, 10, 6, new PixelRect(3, 2, 4, 2));
        for (var y = 0; y < 2; y++)
        {
            for (var x = 0; x < 4; x++)
                Assert.Equal(0xFFFFFFu, At(output, 4, x, y));
        }
    }

    [Fact]
    public void AHorizontalGradientContinuesThroughTheErasedArea()
    {
        // Degradê de 0 a 225 da esquerda para a direita (25 por coluna), igual em todas as linhas.
        var source = Image((x, _) => (uint)(x * 25) * 0x010101u);
        var output = Eraser.Fill(source, 10, 6, new PixelRect(3, 1, 4, 3));
        // Esquerda (coluna 2) = 50, direita (coluna 7) = 175: o meio sobe aos poucos.
        var row = Enumerable.Range(0, 4).Select(x => (int)(At(output, 4, x, 1) & 0xFF)).ToArray();
        Assert.True(row[0] > 50 && row[3] < 175, string.Join(",", row));
        Assert.True(row[0] < row[1] && row[1] < row[2] && row[2] < row[3], string.Join(",", row));
    }

    [Fact]
    public void ARegionAtTheEdgeUsesTheSidesItHas()
    {
        var source = Image((x, y) => x < 5 ? 0x336699u : 0xFFFFFFu);
        var output = Eraser.Fill(source, 10, 6, new PixelRect(0, 0, 3, 6)); // encostada à esquerda, em cima e embaixo
        Assert.All(Enumerable.Range(0, 3 * 6), i => Assert.Equal(0x336699u, At(output, 3, i % 3, i / 3)));
    }

    [Fact]
    public void TheWholeImageFallsBackToItsOwnMostCommonColor()
    {
        var source = Image((x, y) => x == 0 ? 0xFF0000u : 0x00FF00u);
        var output = Eraser.Fill(source, 10, 6, new PixelRect(0, 0, 10, 6));
        Assert.Equal(0x00FF00u, At(output, 10, 0, 0));
    }
}

[Collection(WindowTests.Name)]
public class FrameTests
{
    [Fact]
    public void FrameAddsPaddingRoundedCornersAndKeepsTheImage()
    {
        Sta.Run(() =>
        {
            var image = EditorDocumentTests.MakeImage(40, 40);
            var document = new EditorDocument(image, null);
            document.SetFrame(new FrameStyle(0));
            Assert.Equal((32, 32), document.FrameInset); // 6% de 40 é pouco: vale o mínimo de 32
            Assert.Equal((104, 104), document.OutputSize);

            var result = EditorRenderer.Render(document);
            Assert.Equal(104, result.PixelWidth);
            var output = new byte[104 * 104 * 4];
            result.CopyPixels(output, 104 * 4, 0);
            var source = new byte[40 * 40 * 4];
            image.CopyPixels(source, 40 * 4, 0);
            (byte B, byte G, byte R) Out(int x, int y) => (output[(y * 104 + x) * 4], output[(y * 104 + x) * 4 + 1], output[(y * 104 + x) * 4 + 2]);
            (byte B, byte G, byte R) Src(int x, int y) => (source[(y * 40 + x) * 4], source[(y * 40 + x) * 4 + 1], source[(y * 40 + x) * 4 + 2]);

            Assert.Equal(Src(20, 20), Out(52, 52));             // o meio é a imagem, intacta
            Assert.NotEqual(Src(0, 0), Out(32, 32));            // o canto da imagem foi arredondado
            var corner = Out(1, 1);                              // canto da moldura: começo do degradê azul
            Assert.True(corner.B > 200 && corner.R < 90, corner.ToString());

            document.Undo();
            Assert.Null(document.Frame);
            Assert.Equal((40, 40), document.OutputSize);
        });
    }

    [Fact]
    public void CanvasMapsTheMouseThroughTheFramePadding()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorDocumentTests.MakeImage(200, 100), null);
            document.SetFrame(new FrameStyle(1));
            var canvas = new EditorCanvas(document) { Zoom = 1 };
            var point = new Point(12.5, 40);
            Assert.Equal(point, canvas.ToImage(canvas.FromImage(point)));
            var (insetX, insetY) = document.FrameInset;
            Assert.Equal(new Point(insetX, insetY), canvas.FromImage(new Point(0, 0)));
        });
    }

    [Fact]
    public void RendersTheEditorWithEraserAndFrame()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Captura-testes");
            Directory.CreateDirectory(folder);
            var window = EditorWindow.Create(EditorWindowTests.SampleImage(), null);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            EditorWindowTests.Pump();
            try
            {
                // Apaga a linha 4 inteira com a borracha e a área de "Linha 6" só no meio.
                window.HandleKeyPress(Key.B, ModifierKeys.None);
                foreach (var (from, to) in new[] { (new Point(36, 216), new Point(560, 250)), (new Point(150, 296), new Point(330, 330)) })
                {
                    window.Surface.PointerDown(from);
                    window.Surface.PointerMove(to, shift: false);
                    window.Surface.PointerUp();
                }
                window.HandleKeyPress(Key.F, ModifierKeys.None);
                EditorWindowTests.Pump();
                Assert.NotNull(window.Document.Frame);
                EditorWindowTests.SaveWindow(window, "editor-moldura.png");

                var result = EditorRenderer.Render(window.Document);
                File.WriteAllBytes(Path.Combine(folder, "moldura-final.png"), CaptureOutput.EncodePng(result));
                Assert.Equal(window.Document.OutputSize, (result.PixelWidth, result.PixelHeight));
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }
}
