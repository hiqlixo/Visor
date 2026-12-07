using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Editor;
using Visor.Output;

namespace Visor.Tests;

/// <summary>
/// O editor de verdade, aberto fora da tela, sem foco e sem barra de tarefas. Os gestos e
/// atalhos entram pelos mesmos métodos que o mouse e o teclado usam, sem entrada do Windows
/// (que iria para a janela que o usuário estiver usando). Deixa prints da janela em
/// %TEMP%\Visor-testes para conferência visual.
/// </summary>
[Collection(WindowTests.Name)]
public class EditorWindowTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Visor-testes");

    [Fact]
    public void ToolsShortcutsSelectionCropAndSaveWorkTogether()
    {
        Sta.Run(() =>
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, "editor.png");
            var image = SampleImage();
            File.WriteAllBytes(file, CaptureOutput.EncodePng(image));

            var window = EditorWindow.Create(image, file);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            Pump();
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
                {
                    var handled = window.HandleKeyPress(key, modifiers);
                    Pump();
                    return handled;
                }
                void Drag(double x0, double y0, double x1, double y1)
                {
                    canvas.PointerDown(new Point(x0, y0));
                    for (var i = 1; i <= 8; i++)
                        canvas.PointerMove(new Point(x0 + (x1 - x0) * i / 8, y0 + (y1 - y0) * i / 8), shift: false);
                    canvas.PointerUp();
                    Pump();
                }

                Drag(650, 600, 820, 330);                                  // seta: ferramenta inicial
                Press(Key.R);
                Drag(85, 92, 560, 172);                                    // retângulo nas linhas 1 e 2
                Press(Key.P);
                Drag(95, 255, 545, 335);                                   // pixeliza as linhas 5 e 6
                Press(Key.H);
                Press(Key.D2);
                Drag(95, 176, 545, 210);                                   // marca-texto amarelo na linha 3
                Press(Key.T);
                window.SetColor(0);                                        // vermelho (o 1 agora é a seleção)
                canvas.PointerDown(new Point(840, 545));                   // texto vermelho
                Pump();
                Assert.NotNull(window.ActiveTextBox);
                Assert.False(Press(Key.R)); // com a caixa de texto aberta, letras não trocam de ferramenta
                window.ActiveTextBox!.Text = "Ver aqui";
                window.CommitText();
                Press(Key.E);
                Press(Key.D4);
                Drag(800, 315, 1150, 535);                                 // elipse azul no bloco laranja

                Assert.Equal(
                    [typeof(ArrowAnnotation), typeof(RectangleAnnotation), typeof(PixelateAnnotation), typeof(HighlightAnnotation), typeof(TextAnnotation), typeof(EllipseAnnotation)],
                    document.Annotations.Select(a => a.GetType()));
                Assert.Equal("Ver aqui", ((TextAnnotation)document.Annotations[4]).Text);

                Press(Key.Z, ModifierKeys.Control);
                Assert.Equal(5, document.Annotations.Count);
                Press(Key.Y, ModifierKeys.Control);
                Assert.Equal(6, document.Annotations.Count);

                // Seleciona o retângulo, move 40×10 px e pinta de verde.
                Press(Key.V);
                Assert.True(canvas.PointerDown(new Point(320, 100)));
                canvas.PointerMove(new Point(360, 110), shift: false);
                canvas.PointerUp();
                Press(Key.D3);
                var rectangle = (RectangleAnnotation)document.Annotations[1];
                Assert.Equal(new Rect(125, 102, 475, 80), rectangle.Rect);
                Assert.Equal(EditorPalette.Swatches[2], rectangle.Color);
                SaveWindow(window, "editor-anotado.png");
                Press(Key.Escape);
                Assert.Null(canvas.Selected);
                Assert.True(window.IsVisible); // Esc com algo selecionado só tira a seleção

                // Recorta tirando a faixa escura do topo.
                Press(Key.C);
                Drag(60, 70, 1180, 680);
                Assert.Equal(new Capture.PixelRect(60, 70, 1120, 610), document.Crop);
                SaveWindow(window, "editor-recortado.png");

                Assert.True(window.HasUnsavedChanges);
                Press(Key.S, ModifierKeys.Control);
                Assert.False(window.HasUnsavedChanges);

                // O arquivo salvo tem o recorte e as anotações nos pixels certos (coordenadas menos o recorte).
                var saved = Load(file);
                Assert.Equal(1120, saved.Width);
                Assert.Equal(610, saved.Height);
                var arrow = saved.At(735 - 60, 465 - 70);                                  // meio da seta
                Assert.True(arrow.R > 200 && arrow.G < 90 && arrow.B < 90, $"seta: {arrow}");
                var green = saved.At(125 - 60, 142 - 70);                                  // lado esquerdo do retângulo movido
                Assert.True(green.G > green.R + 40 && green.G > green.B + 40, $"retângulo: {green}");
                var ellipse = saved.At(800 - 60, 425 - 70);                                // ponta esquerda da elipse
                Assert.True(ellipse.B > ellipse.R + 80, $"elipse: {ellipse}");
                var marker = saved.At(540 - 60, 200 - 70);                                 // marca-texto sobre o fundo claro
                Assert.True(marker.R > 230 && marker.B < 205, $"marca-texto: {marker}");
                Assert.Equal(saved.At(100 - 60, 260 - 70), saved.At(105 - 60, 265 - 70)); // mesmo bloco da pixelização
            }
            finally
            {
                window.CloseWithoutSaving();
                Pump();
            }
        });
    }

    /// <summary>Roda a fila do WPF (layout, Loaded, renderização) até ela esvaziar.</summary>
    internal static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    internal static void SaveWindow(Window window, string name)
    {
        window.UpdateLayout();
        var target = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = File.Create(Path.Combine(Folder, name));
        encoder.Save(stream);
    }

    /// <summary>Uma imagem para conferência visual, em %TEMP%\Visor-testes.</summary>
    internal static void SavePng(BitmapSource image, string name)
    {
        Directory.CreateDirectory(Folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(Folder, name));
        encoder.Save(stream);
    }

    private static PixelReader Load(string file)
    {
        var decoder = BitmapDecoder.Create(new Uri(file), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        return new PixelReader(new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgr32, null, 0));
    }

    /// <summary>Uma tela de mentira: faixa escura no topo, linhas de texto e dois blocos coloridos.</summary>
    internal static BitmapSource SampleImage()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245, 247, 250)), null, new Rect(0, 0, 1200, 700));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(30, 41, 59)), null, new Rect(0, 0, 1200, 64));
            var face = new Typeface("Segoe UI");
            dc.DrawText(new FormattedText("Painel de teste do editor", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 26, Brushes.White, 1), new Point(24, 14));
            for (var i = 0; i < 8; i++)
            {
                var line = new FormattedText($"Linha {i + 1}: dado de exemplo 12345-678 / paciente fictício",
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 18, Brushes.DimGray, 1);
                dc.DrawText(line, new Point(40, 100 + i * 40));
            }
            dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(820, 120, 300, 180));
            dc.DrawRectangle(Brushes.Coral, null, new Rect(820, 340, 300, 180));
        }
        var target = new RenderTargetBitmap(1200, 700, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new PixelReader(new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0));
        var bitmap = BitmapSource.Create(1200, 700, 96, 96, PixelFormats.Bgr32, null, pixels.Data, 1200 * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private sealed class PixelReader
    {
        public PixelReader(BitmapSource bitmap)
        {
            Width = bitmap.PixelWidth;
            Height = bitmap.PixelHeight;
            Data = new byte[Width * Height * 4];
            bitmap.CopyPixels(Data, Width * 4, 0);
        }

        public int Width { get; }

        public int Height { get; }

        public byte[] Data { get; }

        public (byte R, byte G, byte B) At(int x, int y)
        {
            var i = (y * Width + x) * 4;
            return (Data[i + 2], Data[i + 1], Data[i]);
        }
    }
}
