using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Annotating;
using Visor.Board;
using Visor.Editor;

namespace Visor.Tests;

/// <summary>
/// Pedido de 15/12/2026 (2.6.0), "tamanho da fonte e outras melhorias do Shottr": o tamanho da letra na barra do texto
/// (editor e quadro), a opacidade das imagens coladas, o Shift+Tab que copia a cor e o Ctrl+2 que amplia no trecho.
/// </summary>
[Collection(WindowTests.Name)]
public class FontSizeAndOverlayTests
{
    [Fact]
    public void SizeStepsWalkThePresetsAndTheFieldReadsCommasAndPx()
    {
        Assert.Equal(20, TextStyleBar.Step(18, 1));
        Assert.Equal(16, TextStyleBar.Step(18, -1));
        Assert.Equal(32, TextStyleBar.Step(27.4, 1));      // de um tamanho fora da lista, o próximo da lista
        Assert.Equal(26, TextStyleBar.Step(27.4, -1));
        Assert.Equal(8, TextStyleBar.Step(8, -1));          // nas pontas da lista, fica
        Assert.Equal(256, TextStyleBar.Step(256, 1));
        Assert.Equal(5, TextStyleBar.Step(5, -1));          // abaixo da lista (digitado), não sobe
        Assert.Equal(26.5, TextStyleBar.ParseSize("26,5"));
        Assert.Equal(26.5, TextStyleBar.ParseSize("26.5"));
        Assert.Equal(40, TextStyleBar.ParseSize(" 40 px "));
        Assert.Equal(TextStyleBar.MaxSize, TextStyleBar.ParseSize("5000"));
        Assert.Equal(TextStyleBar.MinSize, TextStyleBar.ParseSize("1"));
        Assert.Null(TextStyleBar.ParseSize("grande"));
        Assert.Null(TextStyleBar.ParseSize("0"));
        Assert.Equal("26", TextStyleBar.Describe(26));
        Assert.Equal("26,4", TextStyleBar.Describe(26.4));
        Assert.Equal("7,5", TextStyleBar.Describe(7.5));
    }

    [Fact]
    public void TheEditorTextSizeFieldChangesTheTypedTextTheSelectedOnesAndTheNext()
    {
        Sta.Run(() =>
        {
            var window = ViewerTests.Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                window.HandleKeyPress(Key.T, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.TextBar.Visibility);
                Assert.Equal(EditorPalette.TextSize[1], window.TextSize); // de fábrica, o "Médio"

                // Digitando: o campo vale para a caixa aberta, que continua aberta.
                canvas.PointerDown(new Point(100, 560));
                EditorWindowTests.Pump();
                window.ActiveTextBox!.Text = "Grande";
                window.SetTextSize(48);
                Assert.NotNull(window.ActiveTextBox);
                window.CommitText();
                var text = (TextAnnotation)document.Annotations[0];
                Assert.Equal(48, text.FontSize);
                Assert.Equal(0, canvas.Selected);
                Assert.Equal("48", window.TextStyle.SizeBox.Text);

                // Com o texto selecionado, − e + andam pela lista; Ctrl+Shift+< volta.
                window.HandleKeyPress(Key.OemPlus, ModifierKeys.None);
                Assert.Equal(56, ((TextAnnotation)document.Annotations[0]).FontSize);
                window.HandleKeyPress(Key.OemComma, ModifierKeys.Control | ModifierKeys.Shift);
                Assert.Equal(48, ((TextAnnotation)document.Annotations[0]).FontSize);

                // Digitar no campo e apertar Enter.
                var field = window.TextStyle.SizeBox;
                field.Text = "33,5";
                Type(field, Key.Enter);
                Assert.Equal(33.5, ((TextAnnotation)document.Annotations[0]).FontSize);
                field.Text = "não é número";
                Type(field, Key.Enter);
                Assert.Equal(33.5, ((TextAnnotation)document.Annotations[0]).FontSize);
                Assert.Equal("33,5", field.Text);           // volta o de antes

                // Nada selecionado, com a ferramenta T: − muda a letra do próximo texto, que sai com ela.
                window.HandleKeyPress(Key.Escape, ModifierKeys.None);
                window.HandleKeyPress(Key.OemMinus, ModifierKeys.None);
                Assert.Equal(32, window.TextSize);
                canvas.PointerDown(new Point(100, 640));
                EditorWindowTests.Pump();
                window.ActiveTextBox!.Text = "Segundo";
                window.CommitText();
                Assert.Equal(32, ((TextAnnotation)document.Annotations[1]).FontSize);
                Assert.Equal(33.5, ((TextAnnotation)document.Annotations[0]).FontSize);

                // Os dois selecionados (tamanhos diferentes): o campo fica vazio, e escolher iguala os dois.
                canvas.Select(0);
                canvas.ToggleSelected(1);
                Assert.Equal("", window.TextStyle.SizeBox.Text);
                window.SetTextSize(24);
                Assert.All(document.Annotations.OfType<TextAnnotation>(), t => Assert.Equal(24, t.FontSize));
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Assert.Equal(33.5, ((TextAnnotation)document.Annotations[0]).FontSize); // um passo do desfazer
                Assert.Equal(32, ((TextAnnotation)document.Annotations[1]).FontSize);

                // Digitando, Ctrl+Shift+> aumenta a letra da caixa.
                canvas.Select(null);
                canvas.PointerDown(new Point(400, 600));
                EditorWindowTests.Pump();
                var size = window.TextSize;
                Type(window.ActiveTextBox!, Key.OemPeriod, ModifierKeys.Control | ModifierKeys.Shift);
                Assert.Equal(TextStyleBar.Step(size, 1), window.TextSize);
                Assert.NotNull(window.ActiveTextBox);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "editor-tamanho-da-letra.png");
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void PastedImagesGetAnOpacityThatRendersAndIsKept()
    {
        Sta.Run(() =>
        {
            var window = ViewerTests.Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var document = window.Document;
                var red = Solid(Colors.Red, 100, 100);
                document.Add(new ImageAnnotation(new Rect(850, 150, 100, 100), red));
                window.Surface.Select(0);
                EditorWindowTests.Pump();
                Assert.Equal(Visibility.Visible, window.ImageOptions.Visibility);
                Assert.Equal(Visibility.Visible, window.ToolOptions.Visibility);

                window.SetImageOpacity(0.5);
                var image = Assert.IsType<ImageAnnotation>(document.Annotations[0]);
                Assert.Equal(0.5, image.Opacity);
                // Metade vermelho, metade o azul-aço de baixo (70, 130, 180).
                var pixel = PixelOf(EditorRenderer.Render(document), 900, 200);
                Assert.InRange(pixel.R, 155, 170);
                Assert.InRange(pixel.G, 58, 72);
                Assert.InRange(pixel.B, 82, 98);

                // A edição guardada e o quadro levam a opacidade; a opaca grava como antes (sem o campo).
                var json = EditSessions.DescribeAnnotation(image, _ => "colada.png");
                Assert.Equal(0.5, json["opacity"]!.GetValue<double>());
                var back = Assert.IsType<ImageAnnotation>(EditSessions.ReadAnnotation(json, _ => red));
                Assert.Equal(0.5, back.Opacity);
                var opaque = EditSessions.DescribeAnnotation(image with { Opacity = 1 }, _ => "colada.png");
                Assert.Null(opaque["opacity"]);
                Assert.Equal(1, Assert.IsType<ImageAnnotation>(EditSessions.ReadAnnotation(opaque, _ => red)).Opacity);
                var old = new JsonObject { ["type"] = "image", ["rect"] = JsonNode.Parse("[1, 2, 3, 4]"), ["image"] = "colada.png" };
                Assert.Equal(1, Assert.IsType<ImageAnnotation>(EditSessions.ReadAnnotation(old, _ => red)).Opacity);

                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Assert.Equal(1, ((ImageAnnotation)document.Annotations[0]).Opacity);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void ShiftTabCopiesTheColorAndCtrl2ZoomsOnTheSelection()
    {
        Sta.Run(() =>
        {
            var previousCopy = EditorWindow.SetClipboardText;
            var copied = new List<string>();
            EditorWindow.SetClipboardText = copied.Add;
            var window = ViewerTests.Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var color = window.Surface.Color;
                window.CopyColorAt(new Point(900, 200));    // o bloco azul-aço
                Assert.Equal(["#4682B4"], copied);
                Assert.Equal(color, window.Surface.Color);   // a cor da barra não muda (essa é o Tab)
                window.CopyColorAt(new Point(5000, 5000));  // fora da imagem: nada
                Assert.Single(copied);

                // Ctrl+2 sem nada marcado não mexe no zoom; com uma anotação selecionada, amplia nela.
                var canvas = window.Surface;
                var before = canvas.Zoom;
                window.HandleKeyPress(Key.D2, ModifierKeys.Control);
                Assert.Equal(before, canvas.Zoom);
                window.Document.Add(new RectangleAnnotation(new Rect(830, 360, 60, 40), Colors.Red, 3, ShapeFill.None));
                canvas.Select(0);
                window.HandleKeyPress(Key.D2, ModifierKeys.Control);
                EditorWindowTests.Pump();
                Assert.True(canvas.Zoom > before * 2, $"zoom {before} → {canvas.Zoom}");
                Assert.True(canvas.Zoom <= 8);
            }
            finally
            {
                window.CloseWithoutSaving();
                EditorWindow.SetClipboardText = previousCopy;
            }
        });
    }

    [Fact]
    public void TheBoardHasTheSameTextSizeAndImageOpacity()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Visor-testes", "tamanho-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var previousFolder = BoardWindow.Folder;
            BoardWindow.Folder = folder;
            var previousAsk = BoardWindow.AskSaveFailed;
            BoardWindow.AskSaveFailed = _ => MessageBoxResult.No; // nunca a pergunta na tela
            var board = new BoardWindow(BoardWindow.NewPath()) { Left = -20000, Top = -20000, Width = 1100, Height = 700, ShowActivated = false, ShowInTaskbar = false };
            board.Show();
            board.UpdateLayout();
            try
            {
                board.BeginText(null, new Point(200, 200));
                EditorWindowTests.Pump();
                var typing = Assert.IsType<TypingBox>(board.TypingText);
                typing.Box.Text = "Título";
                board.SetTextSize(64);
                Assert.Equal(64, typing.Size);               // a caixa aberta muda na hora
                Assert.True(typing.IsOpen);
                Type(typing.Box, Key.Escape);
                var text = Assert.IsType<TextAnnotation>(Assert.Single(board.Document.Items));
                Assert.Equal(64, text.FontSize);
                Assert.Equal("64", board.TextStyle.SizeBox.Text);

                // Selecionado: Ctrl+Shift+< diminui; o próximo sai com o último tamanho.
                board.Board.Select([0]);
                board.TextStyle.HandleKey(Key.OemComma, ModifierKeys.Control | ModifierKeys.Shift);
                Assert.Equal(56, ((TextAnnotation)board.Document.Items[0]).FontSize);
                board.AddText("Outro", new Point(200, 400));
                Assert.Equal(56, ((TextAnnotation)board.Document.Items[1]).FontSize);

                // Imagem: a barra mostra a opacidade, e escolher muda a selecionada.
                board.AddImage(Solid(Colors.Red, 120, 80), new Point(600, 300));
                EditorWindowTests.Pump();
                Assert.Equal(Visibility.Visible, board.OpacityGroup.Visibility);
                board.SetImageOpacity(0.25);
                Assert.Equal(0.25, Assert.IsType<ImageAnnotation>(board.Document.Items[2]).Opacity);
                board.Board.Select([0]);
                EditorWindowTests.Pump();
                Assert.Equal(Visibility.Collapsed, board.OpacityGroup.Visibility);
            }
            finally
            {
                BoardWindow.Folder = previousFolder;
                board.Close();
                BoardWindow.AskSaveFailed = previousAsk;
            }
        });
    }

    /// <summary>Uma tecla entregue à caixa como o Windows entregaria (PreviewKeyDown no elemento com o foco).</summary>
    private static void Type(UIElement box, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        var source = PresentationSource.FromVisual(box)!;
        var previous = TextStyleBar.ModifiersOverride;
        TextStyleBar.ModifiersOverride = modifiers;
        try
        {
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }
        finally
        {
            TextStyleBar.ModifiersOverride = previous;
        }
    }

    private static BitmapSource Solid(Color color, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, 255);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color PixelOf(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }
}
