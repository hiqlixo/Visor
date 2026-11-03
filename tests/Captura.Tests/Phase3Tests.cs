using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Captura.Capture;
using Captura.Editor;
using Captura.Output;
using Captura.Selection;

namespace Captura.Tests;

public class RulerTests
{
    /// <summary>Tela 20×10 branca com um retângulo azul de x 5 a 14 e y 2 a 7.</summary>
    private static ScreenSnapshot Snapshot()
    {
        var pixels = new byte[20 * 10 * 4];
        for (var y = 0; y < 10; y++)
        {
            for (var x = 0; x < 20; x++)
            {
                var i = (y * 20 + x) * 4;
                var inside = x is >= 5 and < 15 && y is >= 2 and < 8;
                pixels[i] = 255;                            // B
                pixels[i + 1] = (byte)(inside ? 80 : 255);  // G
                pixels[i + 2] = (byte)(inside ? 30 : 255);  // R
            }
        }
        return ScreenSnapshot.FromPixels(new PixelRect(0, 0, 20, 10), pixels, []);
    }

    [Fact]
    public void MeasuresTheBlockUnderTheCursor()
    {
        var span = Ruler.Measure(Snapshot(), 8, 4, new PixelRect(0, 0, 20, 10));
        Assert.Equal(new PixelRect(5, 2, 10, 6), span);
    }

    [Fact]
    public void StopsAtTheMonitorEdge()
    {
        // A linha 1 e a coluna 2 são brancas inteiras; a horizontal para no limite (x = 12).
        var span = Ruler.Measure(Snapshot(), 2, 1, new PixelRect(0, 0, 12, 10));
        Assert.Equal(new PixelRect(0, 0, 12, 10), span);
    }

    [Fact]
    public void SmallAntialiasDifferencesCountAsTheSameColor()
    {
        var snapshot = Snapshot();
        // Escurece um pouco (6 por canal = 18 no total, abaixo da tolerância) a borda direita do bloco.
        for (var y = 2; y < 8; y++)
        {
            var i = (y * 20 + 14) * 4;
            snapshot.Pixels[i] -= 6;
            snapshot.Pixels[i + 1] -= 6;
            snapshot.Pixels[i + 2] -= 6;
        }
        Assert.Equal(10, Ruler.Measure(snapshot, 8, 4, snapshot.Bounds).Width);
    }
}

public class CounterAndSpotlightTests
{
    [Fact]
    public void CountersContinueTheSequence()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorDocumentTests.MakeImage(50, 50), null);
            var canvas = new EditorCanvas(document) { Tool = EditorTool.Counter };
            canvas.PointerDown(new Point(10, 10));
            canvas.PointerDown(new Point(20, 20));
            document.Remove(0);
            canvas.PointerDown(new Point(30, 30));
            Assert.Equal([2, 3], document.Annotations.OfType<CounterAnnotation>().Select(c => c.Number));
        });
    }

    [Fact]
    public void SpotlightDarkensOnlyOutside()
    {
        Sta.Run(() =>
        {
            var image = EditorDocumentTests.MakeImage(40, 40);
            var document = new EditorDocument(image, null);
            document.Add(new SpotlightAnnotation(new Rect(10, 10, 20, 20)));
            var result = EditorRenderer.Render(document);
            var before = new byte[40 * 40 * 4];
            image.CopyPixels(before, 160, 0);
            var after = new byte[40 * 40 * 4];
            result.CopyPixels(after, 160, 0);
            int At(int x, int y) => (y * 40 + x) * 4 + 2; // canal vermelho
            Assert.Equal(before[At(20, 20)], after[At(20, 20)]);       // dentro: igual
            Assert.True(after[At(2, 2)] < before[At(2, 2)] * 0.6);     // fora: bem mais escuro
        });
    }
}

/// <summary>
/// Desenha a seleção (régua, conta-gotas) e a janela fixada direto em PNG, sem mostrar
/// nada na tela do usuário, para revisão visual em %TEMP%\Captura-testes.
/// </summary>
[Collection(WindowTests.Name)]
public class Phase3VisualTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Captura-testes");

    [Fact]
    public void RendersRulerAndColorPickerOverlays()
    {
        Sta.Run(() =>
        {
            Directory.CreateDirectory(Folder);
            var (snapshot, monitor) = FakeScreen();
            foreach (var (mode, name) in new[] { (SelectionMode.Measure, "selecao-regua.png"), (SelectionMode.Color, "selecao-conta-gotas.png") })
            {
                var session = SelectionSession.CreateDetached(snapshot, mode);
                var surface = new OverlaySurface(session, monitor, (150, 190)); // parte lisa do botão azul, abaixo e à esquerda do texto
                surface.Measure(new Size(900, 560));
                surface.Arrange(new Rect(0, 0, 900, 560));
                Save(surface, 900, 560, name);
            }
        });
    }

    [Fact]
    public void RendersAPinnedImageOffScreen()
    {
        Sta.Run(() =>
        {
            Directory.CreateDirectory(Folder);
            var image = RecognitionTests.TextImage(["Fixada na tela", "Arraste, roda do mouse, Esc"], fontSize: 16);
            var pin = PinWindow.Create(image, new PixelRect(-20000, -20000, image.PixelWidth, image.PixelHeight));
            pin.ShowActivated = false;
            pin.Show();
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            try
            {
                Save(pin, (int)pin.ActualWidth, (int)pin.ActualHeight, "fixada.png");
                Assert.True(pin.ActualWidth > image.PixelWidth); // imagem + borda + margem da sombra
            }
            finally
            {
                pin.Close();
            }
        });
    }

    /// <summary>Uma "tela" 900×560: fundo claro, barra escura, um botão azul e texto.</summary>
    private static (ScreenSnapshot, MonitorInfo) FakeScreen()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245, 247, 250)), null, new Rect(0, 0, 900, 560));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(30, 41, 59)), null, new Rect(0, 0, 900, 56));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(59, 130, 246)), null, new Rect(140, 130, 180, 72));
            var face = new Typeface("Segoe UI");
            dc.DrawText(new FormattedText("Salvar alterações", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 16, Brushes.White, 1), new Point(168, 154));
            dc.DrawText(new FormattedText("Texto de exemplo para medir margens", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 16, Brushes.DimGray, 1), new Point(140, 240));
        }
        var target = new RenderTargetBitmap(900, 560, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new byte[900 * 560 * 4];
        new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0).CopyPixels(pixels, 900 * 4, 0);
        var bounds = new PixelRect(0, 0, 900, 560);
        var monitor = new MonitorInfo(bounds, bounds, true, 1.0);
        return (ScreenSnapshot.FromPixels(bounds, pixels, [monitor]), monitor);
    }

    private static void Save(Visual visual, int width, int height, string name)
    {
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = File.Create(Path.Combine(Folder, name));
        encoder.Save(stream);
    }
}
