using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Editor;
using static Captura.Tests.ViewerTests;

namespace Captura.Tests;

/// <summary>Alças das formas, seta curva, estilos do texto e OCR de um trecho no editor.</summary>
[Collection(WindowTests.Name)]
public class EditorPolishTests
{
    [Fact]
    public void ShapesStaySelectedAndTheirHandlesReshapeThem()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;

                // A seta recém-desenhada já fica selecionada; a ponta muda de lugar pela alça.
                Drag(canvas, 600, 600, 800, 420);
                Assert.Equal(0, canvas.Selected);
                Drag(canvas, 800, 420, 900, 380);
                var arrow = (ArrowAnnotation)document.Annotations[0];
                Assert.Equal(new Point(600, 600), arrow.From);
                Assert.Equal(new Point(900, 380), arrow.To);
                Assert.Null(arrow.Control);

                // A alça do meio entorta: a curva passa pelo ponto onde ela foi solta.
                Drag(canvas, arrow.Middle.X, arrow.Middle.Y, 700, 420);
                arrow = (ArrowAnnotation)document.Annotations[0];
                Assert.NotNull(arrow.Control);
                Assert.True((arrow.Middle - new Point(700, 420)).Length < 0.5, $"meio da curva em {arrow.Middle}");
                Assert.True(arrow.HitTest(new Point(700, 420), 2));
                Assert.False(arrow.HitTest(new Point(750, 490), 2)); // onde a seta reta passava

                // Cor e espessura da barra valem para a selecionada.
                window.HandleKeyPress(Key.D4, ModifierKeys.None);
                window.HandleKeyPress(Key.OemPlus, ModifierKeys.None);
                arrow = (ArrowAnnotation)document.Annotations[0];
                Assert.Equal(EditorPalette.Swatches[3], arrow.Color);
                Assert.Equal(EditorPalette.Stroke[2], arrow.Thickness);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "editor-seta-curva.png");

                // Desfazer volta para a seta reta.
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Assert.Null(((ArrowAnnotation)document.Annotations[0]).Control);

                // Retângulo: canto e lado pelas alças; clicar dentro dele com a ferramenta desenha outro.
                window.HandleKeyPress(Key.R, ModifierKeys.None);
                Drag(canvas, 100, 100, 300, 200);
                Assert.Equal(1, canvas.Selected);
                Drag(canvas, 300, 200, 400, 260);
                Assert.Equal(new Rect(100, 100, 300, 160), ((RectangleAnnotation)document.Annotations[1]).Rect);
                Drag(canvas, 100, 180, 50, 180);
                Assert.Equal(new Rect(50, 100, 350, 160), ((RectangleAnnotation)document.Annotations[1]).Rect);
                Drag(canvas, 380, 258, 395, 263); // no traço: move o selecionado
                Assert.Equal(new Rect(65, 105, 350, 160), ((RectangleAnnotation)document.Annotations[1]).Rect);
                Drag(canvas, 200, 160, 260, 210); // dentro: outro retângulo
                Assert.Equal(3, document.Annotations.Count);
                Assert.Equal(new Rect(200, 160, 60, 50), ((RectangleAnnotation)document.Annotations[2]).Rect);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void TextHasLooksFontsBoldAndAScaleHandle()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                window.HandleKeyPress(Key.T, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.TextBar.Visibility);
                canvas.PointerDown(new Point(560, 560));
                EditorWindowTests.Pump();
                window.ActiveTextBox!.Text = "Etiqueta";
                window.SetTextStyle(look: TextLook.Box);           // durante a digitação, vale para este texto
                Assert.Equal(Brushes.White.Color, ((SolidColorBrush)window.ActiveTextBox.Foreground).Color);
                window.CommitText();

                var text = (TextAnnotation)document.Annotations[0];
                Assert.Equal(TextLook.Box, text.Look);
                Assert.Equal(0, canvas.Selected);                   // fica selecionado: a barra vale para ele
                var box = text.Bounds;
                var pixel = PixelOf(EditorRenderer.Render(document), (int)box.X + 3, (int)(box.Y + box.Height / 2));
                Assert.Equal(EditorPalette.Swatches[0], pixel);     // o fundo da etiqueta tem a cor escolhida

                window.SetTextStyle(font: "Georgia");
                window.BoldButton.IsChecked = false;
                text = (TextAnnotation)document.Annotations[0];
                Assert.Equal("Georgia", text.Font);
                Assert.False(text.Bold);

                // Shift + canto aumenta a letra (sem o Shift, o canto muda a largura).
                var size = text.FontSize;
                var corner = text.Bounds.BottomRight;
                Drag(canvas, corner.X, corner.Y, corner.X + (corner.X - text.Bounds.X), corner.Y + (corner.Y - text.Bounds.Y), shift: true);
                Assert.InRange(((TextAnnotation)document.Annotations[0]).FontSize, size * 1.9, size * 2.1);

                // Outro texto herda o estilo escolhido por último.
                window.HandleKeyPress(Key.Escape, ModifierKeys.None);
                canvas.PointerDown(new Point(100, 620));
                EditorWindowTests.Pump();
                window.ActiveTextBox!.Text = "Outro";
                window.CommitText();
                var second = (TextAnnotation)document.Annotations[1];
                Assert.Equal((TextLook.Box, "Georgia", false), (second.Look, second.Font, second.Bold));

                window.SetTextStyle(look: TextLook.Shadow);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "editor-texto.png");
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void OcrReadsOnlyTheDraggedArea()
    {
        Sta.Run(() =>
        {
            var copied = new List<string>();
            var originalClipboard = EditorWindow.SetClipboardText;
            EditorWindow.SetClipboardText = copied.Add;
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                window.HandleKeyPress(Key.C, ModifierKeys.Control | ModifierKeys.Shift);
                Assert.True(canvas.IsPicking);
                Assert.Equal(Visibility.Visible, window.HintBar.Visibility);
                canvas.PointerDown(new Point(30, 92));
                canvas.PointerMove(new Point(560, 172), shift: false);
                EditorWindowTests.SaveWindow(window, "editor-ocr-area.png");
                canvas.PointerUp();                                  // linhas 1 e 2 do exemplo
                Assert.False(canvas.IsPicking);
                WaitFor(() => window.RecognizedText is not null);
                Assert.Contains("Linha 1", window.RecognizedText);
                Assert.Contains("Linha 2", window.RecognizedText);
                Assert.DoesNotContain("Linha 5", window.RecognizedText);
                Assert.DoesNotContain("Painel", window.RecognizedText);
                Assert.Single(copied);

                // Esc desiste sem ler nada.
                window.HandleKeyPress(Key.C, ModifierKeys.Control | ModifierKeys.Shift);
                window.HandleKeyPress(Key.Escape, ModifierKeys.None);
                Assert.False(canvas.IsPicking);
                Assert.True(window.IsVisible);
            }
            finally
            {
                EditorWindow.SetClipboardText = originalClipboard;
                window.CloseWithoutSaving();
            }
        });
    }

    internal static void Drag(EditorCanvas canvas, double x0, double y0, double x1, double y1, bool shift = false)
    {
        canvas.PointerDown(new Point(x0, y0));
        for (var i = 1; i <= 6; i++)
            canvas.PointerMove(new Point(x0 + (x1 - x0) * i / 6, y0 + (y1 - y0) * i / 6), shift);
        canvas.PointerUp();
        EditorWindowTests.Pump();
    }

    private static Color PixelOf(BitmapSource image, int x, int y)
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
            if (clock.ElapsedMilliseconds > 8000)
                throw new TimeoutException("O OCR não terminou a tempo");
            EditorWindowTests.Pump();
            Thread.Sleep(10);
        }
    }
}
