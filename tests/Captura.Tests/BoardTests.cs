using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Annotating;
using Captura.Board;
using Captura.Editor;

namespace Captura.Tests;

/// <summary>O quadro branco (27/11/2026, 1.8.0): vista, documento, arquivo .quadro, gestos e a janela.</summary>
[Collection(WindowTests.Name)]
public class BoardTests
{
    private static readonly Color Red = Color.FromRgb(0xE5, 0x39, 0x35);

    private static BitmapSource Checker(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var v = (byte)(((x / 8) + (y / 8)) % 2 == 0 ? 30 : 220);
                var i = (y * width + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (v, (byte)(255 - v), 90, 255);
            }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static BoardCanvas Canvas(double width = 800, double height = 600)
    {
        var canvas = new BoardCanvas(new BoardDocument());
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        return canvas;
    }

    private static void Drag(BoardCanvas canvas, Point from, Point to, ModifierKeys mods = ModifierKeys.None)
    {
        canvas.PointerDown(from, MouseButton.Left, mods);
        canvas.PointerMove(from + (to - from) / 2, mods);
        canvas.PointerUp(to, mods);
    }

    [Fact]
    public void ViewMapsBothWaysAndZoomKeepsThePointUnderTheMouse()
    {
        var view = new BoardView(120, -40, 2.5);
        var world = new Point(33, 77);
        var back = view.ToWorld(view.ToScreen(world));
        Assert.Equal(world.X, back.X, 9);
        Assert.Equal(world.Y, back.Y, 9);

        var anchor = new Point(300, 200);
        var under = view.ToWorld(anchor);
        var zoomed = view.ZoomAt(anchor, 0.5);
        Assert.Equal(0.5, zoomed.Zoom);
        Assert.Equal(under.X, zoomed.ToWorld(anchor).X, 9);
        Assert.Equal(under.Y, zoomed.ToWorld(anchor).Y, 9);
        Assert.Equal(BoardView.MaxZoom, view.ZoomAt(anchor, 1000).Zoom);
        Assert.Equal(BoardView.MinZoom, view.ZoomAt(anchor, 0.0001).Zoom);

        // Mostrar tudo: centraliza e nunca passa de 100%.
        var fit = BoardView.Fit(new Rect(1000, 1000, 100, 50), new Size(800, 600));
        Assert.Equal(1, fit.Zoom);
        var center = fit.ToScreen(new Point(1050, 1025));
        Assert.Equal(400, center.X, 6);
        Assert.Equal(300, center.Y, 6);
        Assert.True(BoardView.Fit(new Rect(0, 0, 8000, 100), new Size(800, 600)).Zoom < 0.1 + 1e-9);

        Assert.Equal(2, BoardView.Step(1, zoomIn: true));
        Assert.Equal(0.5, BoardView.Step(1, zoomIn: false));
        Assert.Equal(1, BoardView.Step(0.7, zoomIn: true));
    }

    [Fact]
    public void DocumentUndoesRedoesAndReorders()
    {
        var a = new LineAnnotation(new Point(0, 0), new Point(10, 0), Red, 3);
        var b = new LineAnnotation(new Point(0, 5), new Point(10, 5), Red, 3);
        var c = new LineAnnotation(new Point(0, 9), new Point(10, 9), Red, 3);
        var document = new BoardDocument();
        document.Add(a);
        document.Add(b, c);
        Assert.Equal(3, document.Items.Count);
        Assert.True(document.Undo());
        Assert.Single(document.Items);
        Assert.True(document.Redo());
        Assert.Equal(3, document.Items.Count);

        var (front, indices) = AnnotationList.Reorder(document.Items, [0], front: true);
        Assert.Same(a, front[2]);
        Assert.Equal([2], indices);
        var (back, backIndices) = AnnotationList.Reorder(document.Items, [1, 2], front: false);
        Assert.Same(b, back[0]);
        Assert.Same(c, back[1]);
        Assert.Equal([0, 1], backIndices);

        var version = document.Version;
        document.Commit(document.Items); // nada mudou: não vira passo do desfazer
        Assert.Equal(version, document.Version);
    }

    [Fact]
    public void FileKeepsEveryKindOfItemAndTheView()
    {
        Sta.Run(() =>
        {
            var image = Checker(40, 30);
            IReadOnlyList<Annotation> items =
            [
                new ArrowAnnotation(new Point(1, 2), new Point(300, 40), Red, 5, new Point(150, 100), BothEnds: true),
                new LineAnnotation(new Point(-50, -60), new Point(10, 20), Red, 3),
                new RectangleAnnotation(new Rect(-500, 20, 120, 80), Red, 8, ShapeFill.Translucent),
                new EllipseAnnotation(new Rect(10, 10, 60, 40), Red, 3, ShapeFill.Solid),
                new FreehandAnnotation([new Point(0, 0), new Point(5, 9), new Point(30, -4)], Color.FromArgb(0x66, 0xFD, 0xD8, 0x35), 20),
                new TextAnnotation(new Point(5, 5), "Olá, quadro\nsegunda linha", Red, 26, TextLook.Plain, Bold: false, Width: 180),
                new NoteAnnotation(new Rect(400, 400, 200, 200), "Lembrar: ação", Color.FromRgb(0xFD, 0xD8, 0x35)),
                new ImageAnnotation(new Rect(-10, -10, 40, 30), image),
                new ImageAnnotation(new Rect(900, -10, 80, 60), image), // a mesma imagem duas vezes vai uma só vez no arquivo
            ];
            var json = BoardFile.Serialize(new BoardContent(items, new BoardView(12, -34, 0.75)));
            Assert.Single(System.Text.Json.Nodes.JsonNode.Parse(json)!["images"]!.AsObject());

            var loaded = BoardFile.Deserialize(json);
            Assert.Equal(new BoardView(12, -34, 0.75), loaded.View);
            Assert.Equal(items.Count, loaded.Items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                Assert.Equal(items[i].GetType(), loaded.Items[i].GetType());
                Assert.Equal(items[i].Bounds, loaded.Items[i].Bounds);
            }
            Assert.Equal("Lembrar: ação", ((NoteAnnotation)loaded.Items[6]).Text);
            Assert.Equal(180, ((TextAnnotation)loaded.Items[5]).Width);
            Assert.Same(((ImageAnnotation)loaded.Items[7]).Image, ((ImageAnnotation)loaded.Items[8]).Image);
            Assert.Equal(40, ((ImageAnnotation)loaded.Items[7]).Image.PixelWidth);

            // Um item estragado fica de fora; o resto do quadro abre.
            var broken = json.Replace("\"type\":\"line\"", "\"type\":\"desconhecido\"");
            Assert.Equal(items.Count - 1, BoardFile.Deserialize(broken).Items.Count);
            Assert.Throws<FormatException>(() => BoardFile.Deserialize("{\"version\":99,\"items\":[]}"));
        });
    }

    [Fact]
    public void ShapesFollowTheViewAndClicksMakeTheDefaultSize()
    {
        Sta.Run(() =>
        {
            var canvas = Canvas();
            canvas.View = new BoardView(100, 50, 2); // tela = quadro × 2 + (100, 50)
            canvas.Tool = BoardTool.Rectangle;
            canvas.Color = Red;
            Drag(canvas, new Point(100, 50), new Point(300, 250));
            var rect = Assert.IsType<RectangleAnnotation>(Assert.Single(canvas.Document.Items));
            Assert.Equal(new Rect(0, 0, 100, 100), rect.Rect);
            Assert.Equal(Red, rect.Color);
            Assert.Equal([0], canvas.Selection);

            // Um clique: o tamanho padrão centrado no clique.
            canvas.Tool = BoardTool.Ellipse;
            canvas.PointerDown(new Point(500, 450));
            canvas.PointerUp(new Point(500, 450));
            var ellipse = Assert.IsType<EllipseAnnotation>(canvas.Document.Items[^1]);
            Assert.Equal(BoardCanvas.DefaultShape, ellipse.Rect.Size);
            Assert.Equal(new Point(200, 200), new Point(ellipse.Rect.X + ellipse.Rect.Width / 2, ellipse.Rect.Y + ellipse.Rect.Height / 2));

            // Seta com Shift: 45°.
            canvas.Tool = BoardTool.Arrow;
            Drag(canvas, new Point(100, 50), new Point(300, 230), ModifierKeys.Shift);
            var arrow = Assert.IsType<ArrowAnnotation>(canvas.Document.Items[^1]);
            Assert.Equal(arrow.To.X - arrow.From.X, arrow.To.Y - arrow.From.Y, 6);

            // A seta sem arrastar não vira nada.
            var count = canvas.Document.Items.Count;
            canvas.PointerDown(new Point(700, 500));
            canvas.PointerUp(new Point(700, 500));
            Assert.Equal(count, canvas.Document.Items.Count);
        });
    }

    [Fact]
    public void SelectMovesMarqueeSelectsAndHollowShapesArePickedFromInside()
    {
        Sta.Run(() =>
        {
            var canvas = Canvas();
            canvas.Document.Add(
                new RectangleAnnotation(new Rect(100, 100, 200, 150), Red, 3),
                new EllipseAnnotation(new Rect(400, 100, 80, 80), Red, 3, ShapeFill.Solid),
                new LineAnnotation(new Point(100, 400), new Point(300, 400), Red, 3));
            canvas.Tool = BoardTool.Select;

            // Clicar dentro do retângulo vazio pega ele.
            canvas.PointerDown(new Point(200, 170));
            canvas.PointerUp(new Point(200, 170));
            Assert.Equal([0], canvas.Selection);

            // Arrastar move; um passo só no desfazer.
            Drag(canvas, new Point(200, 170), new Point(230, 190));
            Assert.Equal(new Rect(130, 120, 200, 150), ((RectangleAnnotation)canvas.Document.Items[0]).Rect);
            canvas.Document.Undo();
            Assert.Equal(new Rect(100, 100, 200, 150), ((RectangleAnnotation)canvas.Document.Items[0]).Rect);

            // Seleção por área: o que a caixa toca.
            Drag(canvas, new Point(350, 50), new Point(500, 450));
            Assert.Equal([1], canvas.Selection);
            Drag(canvas, new Point(50, 380), new Point(500, 450), ModifierKeys.Shift);
            Assert.Equal([1, 2], canvas.Selection);

            // Clicar no vazio desmarca.
            canvas.PointerDown(new Point(700, 550));
            canvas.PointerUp(new Point(700, 550));
            Assert.Empty(canvas.Selection);

            // Alt + arrasto leva uma cópia.
            Drag(canvas, new Point(440, 140), new Point(540, 140), ModifierKeys.Alt);
            Assert.Equal(4, canvas.Document.Items.Count);
            Assert.Equal(new Rect(400, 100, 80, 80), ((EllipseAnnotation)canvas.Document.Items[1]).Rect);
            Assert.Equal(new Rect(500, 100, 80, 80), ((EllipseAnnotation)canvas.Document.Items[3]).Rect);
            Assert.Equal([3], canvas.Selection);
        });
    }

    [Fact]
    public void PenHighlighterEraserHandAndHandles()
    {
        Sta.Run(() =>
        {
            var canvas = Canvas();
            canvas.Tool = BoardTool.Pen;
            canvas.PointerDown(new Point(100, 100));
            for (var x = 110; x <= 300; x += 10)
                canvas.PointerMove(new Point(x, 100 + (x % 20)));
            canvas.PointerUp(new Point(300, 100));
            var pen = Assert.IsType<FreehandAnnotation>(Assert.Single(canvas.Document.Items));
            Assert.Equal(255, pen.Color.A);

            canvas.Tool = BoardTool.Highlighter;
            Drag(canvas, new Point(100, 300), new Point(400, 300));
            var marker = Assert.IsType<FreehandAnnotation>(canvas.Document.Items[1]);
            Assert.True(marker.Color.A < 255);
            Assert.True(marker.Thickness > pen.Thickness * 3);

            // A borracha apaga o que o caminho toca, num passo só.
            canvas.Tool = BoardTool.Eraser;
            Drag(canvas, new Point(200, 50), new Point(200, 350));
            Assert.Empty(canvas.Document.Items);
            canvas.Document.Undo();
            Assert.Equal(2, canvas.Document.Items.Count);

            // A mão (e o Espaço) só mexem na vista.
            canvas.Tool = BoardTool.Hand;
            Drag(canvas, new Point(400, 300), new Point(350, 320));
            Assert.Equal(new BoardView(-50, 20, 1), canvas.View);
            Assert.Equal(2, canvas.Document.Items.Count);

            // As alças do retângulo selecionado mudam o tamanho.
            canvas.View = BoardView.Default;
            canvas.Tool = BoardTool.Select;
            canvas.Document.Add(new RectangleAnnotation(new Rect(500, 400, 100, 100), Red, 3));
            canvas.Select([2]);
            Drag(canvas, new Point(600, 500), new Point(650, 520));
            Assert.Equal(new Rect(500, 400, 150, 120), ((RectangleAnnotation)canvas.Document.Items[2]).Rect);
        });
    }

    [Fact]
    public void NoteShrinksTheLetterToFitAndRendersOnItsPaper()
    {
        Sta.Run(() =>
        {
            var yellow = Color.FromRgb(0xFD, 0xD8, 0x35);
            var shortNote = new NoteAnnotation(new Rect(0, 0, 200, 200), "Oi", yellow);
            var longNote = shortNote with { Text = string.Join(' ', Enumerable.Repeat("bastante texto aqui", 40)) };
            Assert.True(longNote.FontSize < shortNote.FontSize);
            Assert.Equal(TextAnnotation.ContrastOn(shortNote.Paper), shortNote.Ink);

            var image = BoardCanvas.Render([shortNote], margin: 0);
            Assert.Equal(200, image.PixelWidth);
            var pixel = new byte[4];
            new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(10, 100, 1, 1), pixel, 4, 0);
            var paper = shortNote.Paper;
            Assert.True(Math.Abs(pixel[2] - paper.R) < 6 && Math.Abs(pixel[1] - paper.G) < 6 && Math.Abs(pixel[0] - paper.B) < 6,
                $"fundo da nota: {pixel[2]},{pixel[1]},{pixel[0]} em vez de {paper}");
        });
    }

    [Fact]
    public void WindowWritesTextPastesImagesAndSavesByItself()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Captura-testes", "quadros-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var previousFolder = BoardWindow.Folder;
            var previousCopy = BoardWindow.CopyImage;
            BitmapSource? copied = null;
            BoardWindow.Folder = folder;
            BoardWindow.CopyImage = bitmap => copied = bitmap;
            try
            {
                var path = BoardWindow.NewPath();
                var window = new BoardWindow(path) { Left = -20000, Top = -20000, Width = 1100, Height = 700, ShowActivated = false, ShowInTaskbar = false };
                window.Show();
                window.UpdateLayout();

                // Texto novo pela caixa de digitação.
                window.BeginText(null, new Point(50, 60));
                Assert.NotNull(window.TypingBox);
                window.TypingBox!.Text = "Plano da viagem";
                window.EndText();
                var text = Assert.IsType<TextAnnotation>(Assert.Single(window.Document.Items));
                Assert.Equal("Plano da viagem", text.Text);
                Assert.Equal(new Point(50, 60), text.Position);

                // Apagar o texto todo na edição tira o item.
                window.BeginText(0, default);
                window.TypingBox!.Text = "   ";
                window.EndText();
                Assert.Empty(window.Document.Items);
                window.Document.Undo();

                // Nota: um clique com a ferramenta já abre para escrever.
                window.SetTool(BoardTool.Note);
                window.Board.PointerDown(new Point(700, 300));
                window.Board.PointerUp(new Point(700, 300));
                Assert.NotNull(window.TypingBox);
                window.TypingBox!.Text = "Reservar o hotel";
                window.EndText();
                var note = Assert.IsType<NoteAnnotation>(window.Document.Items[^1]);
                Assert.Equal("Reservar o hotel", note.Text);
                Assert.Equal(BoardCanvas.DefaultNote, note.Color); // com o preto de fábrica na barra, a nota sai amarela

                // Uma captura colada entra inteira quando cabe; uma enorme entra reduzida.
                window.AddImage(Checker(160, 90), new Point(300, 400));
                var small = Assert.IsType<ImageAnnotation>(window.Document.Items[^1]);
                Assert.Equal(new Size(160, 90), small.Rect.Size);
                window.AddImage(Checker(4000, 2000), new Point(0, 0));
                var big = Assert.IsType<ImageAnnotation>(window.Document.Items[^1]);
                Assert.True(big.Rect.Width < 4000 && Math.Abs(big.Rect.Width / big.Rect.Height - 2) < 0.01);
                window.DeleteSelection();

                // Copiar e colar dentro do quadro: cópias deslocadas.
                window.Board.Select([2]);
                window.Copy();
                Assert.NotNull(copied);
                window.Paste();
                var pasted = Assert.IsType<ImageAnnotation>(window.Document.Items[^1]);
                Assert.Equal(small.Rect.X + 24, pasted.Rect.X, 6);
                Assert.Equal(4, window.Document.Items.Count);

                // Print da janela para revisão.
                window.Board.ClearSelection();
                window.FitToContent();
                window.UpdateLayout();
                SaveShot(window, "quadro-janela.png");

                window.Close();
                Assert.True(File.Exists(path));
                var reopened = BoardFile.Load(path);
                Assert.Equal(window.Document.Items.Count, reopened.Items.Count);
                Assert.Contains(reopened.Items, a => a is NoteAnnotation { Text: "Reservar o hotel" });

                // Um quadro novo vazio, fechado sem nada, não vira arquivo.
                var empty = BoardWindow.NewPath();
                var blank = new BoardWindow(empty) { Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
                blank.Show();
                blank.Close();
                Assert.False(File.Exists(empty));
            }
            finally
            {
                BoardWindow.Folder = previousFolder;
                BoardWindow.CopyImage = previousCopy;
            }
        });
    }

    [Fact]
    public void FailedSaveOrCopyKeepsTheBoard()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Captura-testes", "quadros-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var blocker = Path.Combine(folder, "um arquivo");
            File.WriteAllText(blocker, "não é pasta");
            var previousAsk = BoardWindow.AskSaveFailed;
            var previousCopy = BoardWindow.CopyImage;
            var answers = new Queue<MessageBoxResult>([MessageBoxResult.Cancel, MessageBoxResult.No]);
            var asked = 0;
            BoardWindow.AskSaveFailed = _ => { asked++; return answers.Dequeue(); };
            BoardWindow.CopyImage = _ => throw new System.Runtime.InteropServices.ExternalException("ocupada");
            try
            {
                // Um caminho dentro de um arquivo: gravar sempre falha.
                var path = Path.Combine(blocker, "Quadro.quadro");
                var window = new BoardWindow(path) { Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
                window.Show();
                window.Board.AddAndSelect(new RectangleAnnotation(new Rect(10, 10, 80, 60), Colors.Red, 4));

                // A cópia falhou: o recortar não pode apagar.
                Assert.False(window.Copy());
                Assert.Single(window.Document.Items);

                // Cancelar na pergunta deixa a janela aberta, com o item.
                window.Close();
                Assert.Equal(1, asked);
                Assert.True(window.IsVisible);
                Assert.Single(window.Document.Items);

                // "Continuar sem gravar" fecha.
                window.Close();
                Assert.Equal(2, asked);
                Assert.False(window.IsVisible);
            }
            finally
            {
                BoardWindow.AskSaveFailed = previousAsk;
                BoardWindow.CopyImage = previousCopy;
            }
        });
    }

    [Fact]
    public void ToolKeysFollowTheEditorAndTldraw()
    {
        Assert.Equal(BoardTool.Select, BoardWindow.ToolForKey(Key.V));
        Assert.Equal(BoardTool.Hand, BoardWindow.ToolForKey(Key.H));
        Assert.Equal(BoardTool.Pen, BoardWindow.ToolForKey(Key.D));
        Assert.Equal(BoardTool.Eraser, BoardWindow.ToolForKey(Key.B));
        Assert.Equal(BoardTool.Ellipse, BoardWindow.ToolForKey(Key.E));
        Assert.Equal(BoardTool.Ellipse, BoardWindow.ToolForKey(Key.O));
        Assert.Equal(BoardTool.Note, BoardWindow.ToolForKey(Key.N));
        Assert.Null(BoardWindow.ToolForKey(Key.Q));
    }

    private static void SaveShot(Window window, string name)
    {
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var folder = Path.Combine(Path.GetTempPath(), "Captura-testes");
        Directory.CreateDirectory(folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(folder, name));
        encoder.Save(stream);
    }
}
