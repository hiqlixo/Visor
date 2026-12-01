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
/// Ferramentas comuns ao editor e ao quadro (1.9.0): copiar e colar anotações entre as duas telas e a barra do quadro
/// seguindo o selecionado. A área de transferência das anotações é estática, por isso os testes ficam na coleção das
/// janelas (um de cada vez).
/// </summary>
[Collection(WindowTests.Name)]
public class UnifiedToolsTests
{
    private static readonly Color Red = Color.FromRgb(0xE5, 0x39, 0x35);
    private static readonly Color Blue = Color.FromRgb(0x1E, 0x88, 0xE5);

    [Fact]
    public void EditorOnlyAnnotationsBecomeImagesOnTheBoardAndNotesBecomeImagesInTheEditor()
    {
        Sta.Run(() =>
        {
            var image = ImagePixels.From(EditorWindowTests.SampleImage());
            var arrow = new ArrowAnnotation(new Point(10, 10), new Point(200, 80), Red, 5) { Clipped = true };
            var pixelate = new PixelateAnnotation(new Rect(40, 90, 300, 60), 12);
            var spotlight = new SpotlightAnnotation(new Rect(0, 0, 100, 100));
            var offImage = new BlurAnnotation(new Rect(5000, 5000, 50, 50), 8); // fora da imagem: não mostra nada

            var board = AnnotationClipboard.ForBoard([arrow, pixelate, spotlight, offImage], image);
            Assert.Equal(2, board.Count);
            var movedArrow = Assert.IsType<ArrowAnnotation>(board[0]);
            Assert.False(movedArrow.Clipped);
            Assert.Equal(arrow.To, movedArrow.To);
            var picture = Assert.IsType<ImageAnnotation>(board[1]);
            Assert.Equal(new Rect(40, 90, 300, 60), picture.Rect);
            Assert.Equal(300, picture.Image.PixelWidth);
            // A imagem é a pixelização de verdade: blocos de 12 px com uma cor só.
            var pixels = new byte[300 * 60 * 4];
            new FormatConvertedBitmap(picture.Image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 300 * 4, 0);
            Assert.Equal(255, pixels[3]);
            Assert.Equal(pixels[0], pixels[4 * 5]);

            var note = new NoteAnnotation(new Rect(100, 100, 200, 200), "Reservar o hotel", BoardCanvas.DefaultNote);
            var editor = AnnotationClipboard.ForEditor([note, arrow]);
            var noteImage = Assert.IsType<ImageAnnotation>(editor[0]);
            Assert.Equal(new Rect(100, 100, 200, 200), noteImage.Rect);
            Assert.Same(arrow, editor[1]);
        });
    }

    [Fact]
    public void HeldAnnotationsLastUntilTheClipboardChangesAndCountThePastes()
    {
        Sta.Run(() =>
        {
            var line = new LineAnnotation(new Point(0, 0), new Point(50, 0), Red, 3);
            AnnotationClipboard.HoldFromBoard([line], version: 7);
            Assert.Equal(1, AnnotationClipboard.TakeForEditor(7)!.Value.Pastes);
            Assert.Equal(2, AnnotationClipboard.TakeForBoard(7)!.Value.Pastes);
            Assert.Null(AnnotationClipboard.TakeForEditor(8)); // outro programa copiou algo
            AnnotationClipboard.Forget();
            Assert.Null(AnnotationClipboard.TakeForBoard(7));

            // Coladas fora do que aparece: o grupo vai para o meio da vista, mantendo a posição entre eles.
            var a = new RectangleAnnotation(new Rect(5000, 5000, 100, 50), Red, 3);
            var b = new RectangleAnnotation(new Rect(5200, 5000, 100, 50), Red, 3);
            var placed = AnnotationClipboard.Place([a, b], new Vector(10, 10), new Rect(0, 0, 1000, 800));
            var first = ((RectangleAnnotation)placed[0]).Rect;
            var second = ((RectangleAnnotation)placed[1]).Rect;
            Assert.Equal(200, second.X - first.X, 6);
            Assert.Equal(500, (first.Left + second.Right) / 2, 6);
            Assert.Equal(400, first.Y + 25, 6);
            // Visíveis, só andam o passo.
            var near = AnnotationClipboard.Place([new RectangleAnnotation(new Rect(10, 10, 100, 50), Red, 3)], new Vector(16, 16), new Rect(0, 0, 1000, 800));
            Assert.Equal(new Rect(26, 26, 100, 50), ((RectangleAnnotation)near[0]).Rect);
        });
    }

    [Fact]
    public void StyleOfTheSelectionIsTheSameForBothBars()
    {
        var thin = new RectangleAnnotation(new Rect(0, 0, 10, 10), Red, EditorPalette.Stroke[0], ShapeFill.Solid);
        var thick = new EllipseAnnotation(new Rect(0, 0, 10, 10), Red, EditorPalette.Stroke[2]);
        var marker = new FreehandAnnotation([new Point(0, 0), new Point(9, 9)], Color.FromArgb(0x66, Blue.R, Blue.G, Blue.B), EditorPalette.Stroke[1] * 4);
        Assert.Equal(Red, AnnotationStyle.Common([thin, thick], AnnotationStyle.ColorOf));
        Assert.Null(AnnotationStyle.Common([thin, thick], AnnotationStyle.LevelOf));
        Assert.Null(AnnotationStyle.Common([thin, thick], AnnotationStyle.FillOf)); // cheio e só contorno
        Assert.Equal(ShapeFill.Solid, AnnotationStyle.Common([thin, marker], AnnotationStyle.FillOf)); // a caneta não tem
        Assert.Equal(Blue, AnnotationStyle.ColorOf(marker)); // o marca-texto mostra a cor opaca
        Assert.Equal(1, AnnotationStyle.LevelOf(marker)); // e o nível da caneta, não 4× mais grosso
        Assert.Equal(2, AnnotationStyle.LevelOf(new TextAnnotation(new Point(0, 0), "a", Red, EditorPalette.TextSize[2], TextLook.Plain, Bold: false)));
        Assert.Null(AnnotationStyle.ColorOf(new EraseAnnotation(new Rect(0, 0, 5, 5))));
    }

    [Fact]
    public void AnnotationsCopiedInTheEditorPasteOnTheBoardAndBack()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Visor-testes", "unificar-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var previousFolder = BoardWindow.Folder;
            var previousBoardCopy = BoardWindow.CopyImage;
            var previousEditorCopy = EditorWindow.SetClipboardImage;
            var previousEditorVersion = EditorWindow.ClipboardVersion;
            var previousBoardVersion = BoardWindow.ClipboardVersion;
            var thread = Environment.CurrentManagedThreadId;
            uint version = 0xB0A2D000;
            BoardWindow.Folder = folder;
            BoardWindow.CopyImage = _ => { };
            var previousAsk = BoardWindow.AskSaveFailed;
            var saveFailed = false;
            BoardWindow.AskSaveFailed = _ => { saveFailed = true; return System.Windows.MessageBoxResult.No; }; // nunca a pergunta na tela
            EditorWindow.SetClipboardImage = (image, png) =>
            {
                if (Environment.CurrentManagedThreadId != thread)
                    previousEditorCopy(image, png);
            };
            EditorWindow.ClipboardVersion = () => Environment.CurrentManagedThreadId == thread ? version : previousEditorVersion();
            BoardWindow.ClipboardVersion = () => Environment.CurrentManagedThreadId == thread ? version : previousBoardVersion();
            var editor = ViewerTests.Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            var board = new BoardWindow(BoardWindow.NewPath()) { Left = -20000, Top = -20000, Width = 1100, Height = 700, ShowActivated = false, ShowInTaskbar = false };
            board.Show();
            board.UpdateLayout();
            try
            {
                // No editor: um retângulo e um trecho pixelizado; o retângulo selecionado vai para o Ctrl+C.
                editor.HandleKeyPress(Key.R, ModifierKeys.None);
                EditorPolishTests.Drag(editor.Surface, 100, 450, 300, 550);
                Assert.IsType<RectangleAnnotation>(editor.Surface.SelectedAnnotation);
                editor.HandleKeyPress(Key.C, ModifierKeys.Control);

                // No quadro, Ctrl+V cola o retângulo (fora da vista vazia, vai para o meio dela).
                var before = board.Document.Version; // abrir o quadro já conta uma (Reset)
                Assert.False(board.Paste());
                var rectangle = Assert.IsType<RectangleAnnotation>(Assert.Single(board.Document.Items));
                Assert.Equal(new Size(200, 100), rectangle.Rect.Size);
                Assert.True(rectangle.Rect.IntersectsWith(board.Board.VisibleWorld));
                Assert.Equal([0], board.Board.Selection);

                // A barra do quadro mostra a cor e o tamanho do selecionado (o vermelho do editor, não o preto de fábrica).
                Assert.Equal(Red, board.Board.Color);
                Assert.Equal(AnnotationStyle.LevelOf(rectangle), board.Board.SizeLevel);
                Assert.Contains(board.FindName("Swatches") is Panel swatches ? swatches.Children.OfType<RadioButton>() : [],
                    s => s.IsChecked == true && ((SolidColorBrush)s.Background).Color == Red);
                Assert.Equal(before + 1, board.Document.Version); // só a colagem: mostrar o estilo não mudou nada

                // Uma nota copiada no quadro entra no editor como imagem, no meio da captura.
                board.AddAndSelectNote(new Rect(0, 0, 200, 200), "Reservar o hotel");
                board.Copy();
                editor.HandleKeyPress(Key.V, ModifierKeys.Control);
                var pasted = Assert.IsType<ImageAnnotation>(editor.Document.Annotations[^1]);
                Assert.Equal(200, pasted.Rect.Width, 6);
                var crop = editor.Document.Crop;
                Assert.True(pasted.Rect.IntersectsWith(new Rect(crop.X, crop.Y, crop.Width, crop.Height)));

                // Outro programa copiou algo: o Ctrl+V do quadro já não cola a nota de novo.
                version++;
                var count = board.Document.Items.Count;
                board.Paste();
                Assert.True(board.Document.Items.Count == count || board.Document.Items[^1] is ImageAnnotation or TextAnnotation);

                // O que entrou (também a imagem que estiver copiada no PC) vai para o arquivo em segundo plano.
                Assert.True(board.Save(wait: true), board.Status.Text);
            }
            finally
            {
                AnnotationClipboard.Forget();
                BoardWindow.Folder = previousFolder;
                BoardWindow.CopyImage = previousBoardCopy;
                EditorWindow.SetClipboardImage = previousEditorCopy;
                EditorWindow.ClipboardVersion = previousEditorVersion;
                BoardWindow.ClipboardVersion = previousBoardVersion;
                board.Close();
                BoardWindow.AskSaveFailed = previousAsk;
                editor.CloseWithoutSaving();
            }
            Assert.False(saveFailed);
        });
    }

    [Fact]
    public void AnImageTiedToTheWindowThreadStillSavesInTheBackground()
    {
        Sta.Run(() =>
        {
            // Uma imagem que não foi congelada pertence à thread que a criou: a gravação do quadro, em segundo plano,
            // não podia ler os pixels dela.
            var loose = new WriteableBitmap(40, 30, 96, 96, PixelFormats.Bgra32, null);
            var items = BoardFile.ForOtherThread([new ImageAnnotation(new Rect(0, 0, 40, 30), loose), new LineAnnotation(new Point(0, 0), new Point(9, 9), Red, 3)]);
            var json = Task.Run(() => BoardFile.Serialize(new BoardContent(items, BoardView.Default))).GetAwaiter().GetResult();
            var back = BoardFile.Deserialize(json);
            Assert.Equal(40, Assert.IsType<ImageAnnotation>(back.Items[0]).Image.PixelWidth);
            Assert.IsType<LineAnnotation>(back.Items[1]);
        });
    }

    /// <summary>Uma tecla entregue à caixa como o Windows entregaria (PreviewKeyDown no elemento com o foco).</summary>
    private static void Type(UIElement box, Key key)
    {
        var source = PresentationSource.FromVisual(box)!;
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    [Fact]
    public void TheBoardTextUsesTheEditorTypingBoxAndEscConfirmsOnBoth()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Visor-testes", "caixa-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var previousFolder = BoardWindow.Folder;
            BoardWindow.Folder = folder;
            var previousAsk = BoardWindow.AskSaveFailed;
            BoardWindow.AskSaveFailed = _ => System.Windows.MessageBoxResult.No; // nunca a pergunta na tela
            var board = new BoardWindow(BoardWindow.NewPath()) { Left = -20000, Top = -20000, Width = 1100, Height = 700, ShowActivated = false, ShowInTaskbar = false };
            board.Show();
            board.UpdateLayout();
            var editor = ViewerTests.Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                // No quadro: a caixa do editor, com as 7 alças e a barra de estilo à vista.
                board.BeginText(null, new Point(200, 200));
                EditorWindowTests.Pump();
                var typing = Assert.IsType<TypingBox>(board.TypingText);
                Assert.Equal(7, typing.Grips.Count);
                Assert.Equal(Visibility.Visible, board.TextBar.Visibility);
                typing.Box.Text = "Primeira linha";
                Type(typing.Box, Key.Enter);                 // no quadro, Enter quebra a linha
                Assert.True(typing.IsOpen);
                var etiqueta = board.TextLooks.Children.OfType<RadioButton>().Single(b => (TextLook)b.Tag == TextLook.Box);
                etiqueta.IsChecked = true;                   // durante a digitação, vale para este texto
                Assert.Equal(TextLook.Box, typing.Look);
                board.BoldButton.IsChecked = true;
                Type(typing.Box, Key.Escape);                // Esc confirma
                Assert.Null(board.TypingText);
                var text = Assert.IsType<TextAnnotation>(Assert.Single(board.Document.Items));
                Assert.Equal(("Primeira linha", TextLook.Box, true), (text.Text, text.Look, text.Bold));
                Assert.Equal(new Point(200, 200), text.Position);

                // Reabrir o texto mostra o estilo dele na barra; apagar tudo e confirmar tira o texto.
                board.BeginText(0, default);
                EditorWindowTests.Pump();
                Assert.True(etiqueta.IsChecked);
                board.TypingText!.Box.Text = "";
                Type(board.TypingText.Box, Key.Escape);
                Assert.Empty(board.Document.Items);

                // No editor, Esc na caixa também confirma (antes desistia do texto).
                editor.HandleKeyPress(Key.T, ModifierKeys.None);
                editor.Surface.PointerDown(new Point(560, 560));
                EditorWindowTests.Pump();
                editor.ActiveTextBox!.Text = "Fica";
                Type(editor.ActiveTextBox, Key.Escape);
                Assert.Null(editor.ActiveTextBox);
                Assert.Equal("Fica", Assert.IsType<TextAnnotation>(Assert.Single(editor.Document.Annotations)).Text);
            }
            finally
            {
                BoardWindow.Folder = previousFolder;
                board.Close();
                BoardWindow.AskSaveFailed = previousAsk;
                editor.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void SeveralAnnotationsInTheEditorMoveRecolorCopyAndDeleteTogether()
    {
        Sta.Run(() =>
        {
            var previousVersion = EditorWindow.ClipboardVersion;
            var previousCopy = EditorWindow.SetClipboardImage;
            var thread = Environment.CurrentManagedThreadId;
            EditorWindow.ClipboardVersion = () => Environment.CurrentManagedThreadId == thread ? 0xED170000u : previousVersion();
            EditorWindow.SetClipboardImage = (image, png) =>
            {
                if (Environment.CurrentManagedThreadId != thread)
                    previousCopy(image, png);
            };
            var window = ViewerTests.Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                window.HandleKeyPress(Key.R, ModifierKeys.None);
                EditorPolishTests.Drag(canvas, 100, 100, 200, 160);
                EditorPolishTests.Drag(canvas, 400, 300, 500, 380);
                window.HandleKeyPress(Key.E, ModifierKeys.None);
                EditorPolishTests.Drag(canvas, 700, 100, 800, 200);
                Assert.Equal(3, document.Annotations.Count);

                // Seleção: clique num, Shift + clique no outro (Shift + clique de novo tira).
                window.HandleKeyPress(Key.V, ModifierKeys.None);
                canvas.PointerDown(new Point(100, 130));
                canvas.PointerUp();
                canvas.PointerDown(new Point(400, 340), add: true);
                canvas.PointerUp();
                Assert.Equal([0, 1], canvas.Selection);
                Assert.Null(canvas.SelectedAnnotation); // com várias, nada de alças
                canvas.PointerDown(new Point(750, 100), add: true);
                canvas.PointerUp();
                canvas.PointerDown(new Point(750, 100), add: true);
                canvas.PointerUp();
                Assert.Equal([0, 1], canvas.Selection);

                // Arrastar uma leva as duas, num passo só do desfazer.
                EditorPolishTests.Drag(canvas, 100, 130, 130, 150);
                Assert.Equal(new Rect(130, 120, 100, 60), ((RectangleAnnotation)document.Annotations[0]).Rect);
                Assert.Equal(new Rect(430, 320, 100, 80), ((RectangleAnnotation)document.Annotations[1]).Rect);
                Assert.Equal([0, 1], canvas.Selection);
                document.Undo();
                Assert.Equal(new Rect(100, 100, 100, 60), ((RectangleAnnotation)document.Annotations[0]).Rect);
                document.Redo();

                // A cor e a seta valem para as duas; a elipse fica como estava.
                window.SetColor(3);
                Assert.All(document.Annotations.Take(2), a => Assert.Equal(EditorPalette.Swatches[3], ((RectangleAnnotation)a).Color));
                Assert.Equal(EditorPalette.Swatches[0], ((EllipseAnnotation)document.Annotations[2]).Color);
                window.HandleKeyPress(Key.Right, ModifierKeys.Shift);
                Assert.Equal(140, ((RectangleAnnotation)document.Annotations[0]).Rect.X, 6);
                Assert.Equal(440, ((RectangleAnnotation)document.Annotations[1]).Rect.X, 6);

                // ] leva as duas para cima da elipse, ainda selecionadas.
                window.HandleKeyPress(Key.OemCloseBrackets, ModifierKeys.None);
                Assert.IsType<EllipseAnnotation>(document.Annotations[0]);
                Assert.Equal([1, 2], canvas.Selection);

                // Ctrl+C e Ctrl+V colam as duas, selecionadas.
                window.HandleKeyPress(Key.C, ModifierKeys.Control);
                window.HandleKeyPress(Key.V, ModifierKeys.Control);
                Assert.Equal(5, document.Annotations.Count);
                Assert.Equal([3, 4], canvas.Selection);

                // Clicar numa das selecionadas sem arrastar deixa só ela.
                var only = ((RectangleAnnotation)document.Annotations[3]).Rect;
                canvas.PointerDown(new Point(only.Left, only.Top + 20));
                canvas.PointerUp();
                Assert.Equal([3], canvas.Selection);

                // Ctrl+A pega todas; Delete apaga todas num passo.
                window.HandleKeyPress(Key.A, ModifierKeys.Control);
                Assert.Equal(5, canvas.Selection.Count);
                window.HandleKeyPress(Key.Delete, ModifierKeys.None);
                Assert.Empty(document.Annotations);
                Assert.True(window.IsVisible); // Delete com seleção não leva o arquivo para a Lixeira
                document.Undo();
                Assert.Equal(5, document.Annotations.Count);
            }
            finally
            {
                AnnotationClipboard.Forget();
                EditorWindow.ClipboardVersion = previousVersion;
                EditorWindow.SetClipboardImage = previousCopy;
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void TheBoardKeysMatchTheEditorAndTheImageOpensOnTheBoardWithItsAnnotations()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Visor-testes", "teclas-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var previousFolder = BoardWindow.Folder;
            var previousAsk = BoardWindow.AskSaveFailed;
            var previousBoard = EditorWindow.BoardToOpen;
            BoardWindow.Folder = folder;
            BoardWindow.AskSaveFailed = _ => System.Windows.MessageBoxResult.No;
            var board = new BoardWindow(BoardWindow.NewPath()) { Left = -20000, Top = -20000, Width = 1100, Height = 700, ShowActivated = false, ShowInTaskbar = false };
            board.Show();
            board.UpdateLayout();
            EditorWindow.BoardToOpen = () => board;
            var editor = ViewerTests.Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                // Teclas: o P é do esconder do editor (no quadro não faz nada), L é a seta sem ponta, 2 a 6 são as cores.
                Assert.False(board.PlainKey(Key.P));
                Assert.Null(BoardWindow.ToolForKey(Key.P));
                Assert.True(board.PlainKey(Key.L));
                Assert.Equal((BoardTool.Arrow, ArrowEnds.Line), (board.Board.Tool, board.Board.ArrowEnds));
                Assert.Equal(Visibility.Visible, board.EndsGroup.Visibility);
                board.PlainKey(Key.A);
                Assert.Equal(ArrowEnds.One, board.Board.ArrowEnds);
                board.PlainKey(Key.D3);
                Assert.Equal(EditorPalette.Swatches[2], board.Board.Color); // o 3 é a mesma cor (verde) nas duas telas
                board.PlainKey(Key.NumPad5);
                Assert.Equal(EditorPalette.Swatches[4], board.Board.Color); // o 5, o preto

                // As pontas da barra convertem a selecionada: seta ↔ linha.
                board.Board.AddAndSelect(new ArrowAnnotation(new Point(0, 0), new Point(100, 50), Red, 3));
                board.Ends.Children.OfType<RadioButton>().Single(b => (string)b.Tag == "Line").IsChecked = true;
                Assert.IsType<LineAnnotation>(Assert.Single(board.Document.Items));
                board.Ends.Children.OfType<RadioButton>().Single(b => (string)b.Tag == "Both").IsChecked = true;
                Assert.True(Assert.IsType<ArrowAnnotation>(Assert.Single(board.Document.Items)).BothEnds);
                board.Document.Reset([]);

                // Abrir no quadro: a imagem vira um item e as anotações vêm soltas por cima, no mesmo lugar dela.
                editor.HandleKeyPress(Key.R, ModifierKeys.None);
                EditorPolishTests.Drag(editor.Surface, 100, 450, 300, 550);
                editor.HandleKeyPress(Key.B, ModifierKeys.Control);
                Assert.Equal(2, board.Document.Items.Count);
                var picture = Assert.IsType<ImageAnnotation>(board.Document.Items[0]);
                var rectangle = Assert.IsType<RectangleAnnotation>(board.Document.Items[1]);
                var crop = editor.Document.Crop;
                Assert.Equal(new Size(crop.Width, crop.Height), picture.Rect.Size);
                Assert.Equal(100, rectangle.Rect.X - picture.Rect.X, 6);
                Assert.Equal(450, rectangle.Rect.Y - picture.Rect.Y, 6);
                Assert.Equal(2, board.Board.Selection.Count);
                Assert.True(board.Board.VisibleWorld.Contains(new Point(picture.Rect.X + picture.Rect.Width / 2, picture.Rect.Y + picture.Rect.Height / 2)));
                Assert.True(board.Save(wait: true), board.Status.Text);
            }
            finally
            {
                EditorWindow.BoardToOpen = previousBoard;
                BoardWindow.Folder = previousFolder;
                board.Close();
                BoardWindow.AskSaveFailed = previousAsk;
                editor.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void AnImageDecodedOnTheWindowThreadIsSavedInTheBackground() => Sta.Run(() =>
    {
        // Como o PNG da área de transferência (ImageFiles.FromClipboard): decodificado na thread da janela e congelado.
        var source = BitmapSource.Create(4, 3, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)0x80, 4 * 3 * 4).ToArray(), 16);
        var frame = BitmapFrame.Create(new MemoryStream(Output.CaptureOutput.EncodePng(source)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();

        // A gravação do quadro roda em segundo plano e falhava com "o thread de chamada não pode acessar este objeto".
        var png = Task.Run(() => Output.CaptureOutput.EncodePng(frame)).GetAwaiter().GetResult();
        var back = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.Equal(4, back.PixelWidth);
        Assert.Equal(3, back.PixelHeight);

        var path = Path.Combine(Path.GetTempPath(), "Visor-testes", "quadro-thread-" + Guid.NewGuid().ToString("N")[..8] + ".quadro");
        var items = BoardFile.ForOtherThread([new ImageAnnotation(new Rect(0, 0, 4, 3), frame)]);
        Task.Run(() => BoardFile.Save(path, new BoardContent(items, new BoardView(0, 0, 1)))).GetAwaiter().GetResult();
        Assert.Single(BoardFile.Load(path).Items);
        File.Delete(path);
    });
}

internal static class BoardWindowTestExtensions
{
    /// <summary>Uma nota pronta, selecionada (sem passar pela caixa de digitação).</summary>
    public static void AddAndSelectNote(this BoardWindow window, Rect rect, string text) =>
        window.Board.AddAndSelect(new NoteAnnotation(rect, text, BoardCanvas.DefaultNote));
}
