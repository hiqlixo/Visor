using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Annotating;
using Visor.Board;
using Visor.Editor;
using Visor.Output;
using static Visor.Tests.ViewerTests;
using static Visor.Tests.ViewerToolsTests;

namespace Visor.Tests;

/// <summary>Os pedidos de 02/01/2027 (2.16.0): texto que quebra sozinho, régua de dois cliques e copiar o GIF editado.</summary>
[Collection(WindowTests.Name)]
public class RulerWrapAndGifCopyTests
{
    private const string LongText = "Uma frase comprida, dessas que antes faziam a caixa atravessar a imagem inteira e sair pelo outro lado dela";

    // Régua

    [Fact]
    public void RulerShowsTheDistanceInImagePixels() => Sta.Run(() =>
    {
        var flat = new MeasureAnnotation(new Point(10, 50), new Point(130, 50), Colors.Red, 5);
        Assert.Equal("120 px", flat.Label);
        Assert.Equal("90 px", new MeasureAnnotation(new Point(10, 95), new Point(10, 5), Colors.Red, 5).Label);
        Assert.Equal("150 px · 120 × 90", new MeasureAnnotation(new Point(130, 95), new Point(10, 5), Colors.Red, 5).Label);

        // Puxar uma ponta mede de novo, em pixels inteiros; Shift mantém a reta.
        var pulled = (MeasureAnnotation)AnnotationHandles.Drag(flat, Handle.End, new Point(209.6, 53.2), shift: true, snap: 1);
        Assert.Equal(new Point(210, 50), pulled.To);
        Assert.Equal("200 px", pulled.Label);

        // Redimensionar a imagem à metade: a medida é a da imagem nova.
        Assert.Equal("60 px", ((MeasureAnnotation)flat.Map(new Matrix(0.5, 0, 0, 0.5, 0, 0))).Label);

        // Medir a imagem de ponta a ponta não aumenta a tela.
        var document = new EditorDocument(ImagePixels.From(EditorWindowTests.SampleImage()), null, null);
        document.Add(new MeasureAnnotation(new Point(0, 300), new Point(1200, 300), Colors.Red, 8));
        Assert.Equal((1200, 700), (document.Extent.Width, document.Extent.Height));
    });

    [Fact]
    public void RulerMeasuresBetweenTwoClicks() => Sta.Run(() =>
    {
        var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
        try
        {
            var canvas = window.Surface;
            void Click(double x, double y, bool shift = false)
            {
                canvas.PointerDown(new Point(x, y), add: shift);
                canvas.PointerUp();
            }
            MeasureAnnotation Last() => Assert.IsType<MeasureAnnotation>(window.Document.Annotations[^1]);

            Assert.True(window.HandleKeyPress(Key.G, ModifierKeys.None));
            Assert.Equal(EditorTool.Ruler, canvas.Tool);

            // O cartão azul do exemplo vai de 820 a 1120: 300 px.
            Click(820.3, 210);
            Assert.True(canvas.IsMeasuring);
            Assert.Empty(window.Document.Annotations);
            canvas.PointerMove(new Point(1000, 260), shift: false);
            Assert.True(canvas.IsMeasuring); // só mexer o mouse não termina
            Click(1120.2, 209.8);
            Assert.False(canvas.IsMeasuring);
            Assert.Equal((new Point(820, 210), new Point(1120, 210)), (Last().From, Last().To));
            Assert.Equal("300 px", Last().Label);
            Assert.Same(Last(), canvas.SelectedAnnotation); // com as alças nas pontas

            // Duplo clique não faz uma régua de 0 px; Esc desiste sem fechar a janela nem apagar a anterior.
            Click(100, 400);
            Click(100, 400);
            Assert.True(canvas.IsMeasuring);
            window.HandleKeyPress(Key.Escape, ModifierKeys.None);
            Assert.False(canvas.IsMeasuring);
            Assert.True(window.IsVisible);
            Assert.Single(window.Document.Annotations);

            // Shift no segundo clique: reta. Fora da imagem: vale na borda.
            Click(100, 560);
            Click(400, 575, shift: true);
            Assert.Equal("300 px", Last().Label);
            Click(600, 620);
            Click(1290, 620);
            Assert.Equal(new Point(1200, 620), Last().To);

            // Arrastar também mede, e trocar de ferramenta desiste da que está no meio.
            canvas.PointerDown(new Point(820, 340));
            canvas.PointerMove(new Point(820, 520), shift: false);
            canvas.PointerUp();
            Assert.Equal("180 px", Last().Label);
            Click(500, 400);
            window.HandleKeyPress(Key.A, ModifierKeys.None);
            Assert.False(canvas.IsMeasuring);
            Assert.Equal(4, window.Document.Annotations.Count);

            // No meio de uma régua, desfazer não deixa a linha presa ao mouse.
            window.HandleKeyPress(Key.G, ModifierKeys.None);
            Click(500, 400);
            window.HandleKeyPress(Key.Z, ModifierKeys.Control);
            Assert.False(canvas.IsMeasuring);
            window.HandleKeyPress(Key.Y, ModifierKeys.Control);

            window.Document.Add(new MeasureAnnotation(new Point(440, 440), new Point(700, 560), EditorPalette.Swatches[3], 5));
            window.Document.Add(new MeasureAnnotation(new Point(60, 440), new Point(90, 440), EditorPalette.Swatches[5], 5)); // curta: a medida fica ao lado
            canvas.Select(0);
            EditorWindowTests.Pump();
            EditorWindowTests.SaveWindow(window, "editor-regua.png");

            // Sai na imagem: no meio da primeira, a etiqueta na cor da barra.
            var color = EditorPalette.Swatches[0];
            var image = EditorRenderer.Render(window.Document);
            var painted = 0;
            for (var y = 200; y < 220; y++)
            {
                for (var x = 950; x < 990; x++)
                {
                    var (r, g, b, _) = Bgra(image, x, y);
                    if (Math.Abs(r - color.R) + Math.Abs(g - color.G) + Math.Abs(b - color.B) < 40)
                        painted++;
                }
            }
            Assert.InRange(painted, 300, 790); // o fundo da etiqueta, com a letra por cima
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    });

    // Texto

    [Fact]
    public void LongTextWrapsByItselfInTheEditor() => Sta.Run(() =>
    {
        var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
        try
        {
            var canvas = window.Surface;
            TextAnnotation Type(Point at, string text)
            {
                window.HandleKeyPress(Key.T, ModifierKeys.None);
                canvas.Select(null);
                canvas.PointerDown(at);
                EditorWindowTests.Pump();
                window.ActiveTextBox!.Text = text;
                EditorWindowTests.Pump();
                return window.Document.Annotations.Count > 0 ? (TextAnnotation)window.Document.Annotations[^1] : null!;
            }
            TextAnnotation Commit()
            {
                window.CommitText();
                return (TextAnnotation)window.Document.Annotations[^1];
            }
            var size = EditorPalette.TextSize[1];

            // No meio da imagem: quebra em umas 45 letras, já digitando, e o texto pronto fica igual.
            Type(new Point(60, 420), LongText);
            var box = window.ActiveTextBox!;
            Assert.Equal(TextWrapping.Wrap, box.TextWrapping);
            Assert.Equal(size * 24, window.TypedWidth(box), 3);
            EditorWindowTests.SaveWindow(window, "editor-texto-quebra.png");
            box.Text = "Curto"; // apagou: a caixa volta a seguir o texto
            EditorWindowTests.Pump();
            Assert.Equal(TextWrapping.NoWrap, box.TextWrapping);
            box.Text = LongText;
            EditorWindowTests.Pump();
            var middle = Commit();
            Assert.Equal(size * 24, middle.Width!.Value, 3);
            Assert.True(middle.Bounds.Height > size * 2.4, "não quebrou");

            // Perto da borda: quebra antes dela, e a tela não cresce.
            Type(new Point(800, 560), LongText);
            var edge = Commit();
            Assert.True(edge.Bounds.Right <= 1200, $"termina em {edge.Bounds.Right}");
            Assert.Equal(1200, window.Document.Extent.Width);

            // Curto: sem largura, como sempre.
            Type(new Point(60, 620), "Curto");
            Assert.Null(Commit().Width);

            // Mover a caixa quebrada não muda as linhas.
            Type(new Point(60, 300), LongText);
            box = window.ActiveTextBox!;
            window.MoveTypedText(box, new Point(900, 300));
            EditorWindowTests.Pump();
            Assert.Equal(size * 24, Commit().Width!.Value, 3);

            // Um texto comprido de antes abre e fecha como estava.
            window.Document.Add(new TextAnnotation(new Point(20, 150), LongText, Colors.Black, 26));
            var index = window.Document.Annotations.Count - 1;
            var version = window.Document.Version;
            canvas.PointerDown(new Point(300, 165));
            canvas.PointerUp();
            EditorWindowTests.Pump();
            Assert.NotNull(window.ActiveTextBox);
            window.CommitText();
            Assert.Null(((TextAnnotation)window.Document.Annotations[index]).Width);
            Assert.Equal(version, window.Document.Version);
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    });

    [Fact]
    public void LongTextWrapsByItselfOnTheBoard() => Sta.Run(() =>
    {
        var (folder, ask) = (BoardWindow.Folder, BoardWindow.AskSaveFailed);
        BoardWindow.Folder = FreshFolder("quadro-quebra");
        BoardWindow.AskSaveFailed = _ => MessageBoxResult.No;
        var board = new BoardWindow(BoardWindow.NewPath()) { Left = -20000, Top = -20000, Width = 1100, Height = 700, ShowActivated = false, ShowInTaskbar = false };
        board.Show();
        board.UpdateLayout();
        try
        {
            board.BeginText(null, new Point(100, 100));
            EditorWindowTests.Pump();
            board.TypingText!.Box.Text = LongText;
            board.EndText();
            var typed = Assert.IsType<TextAnnotation>(board.Document.Items[^1]);
            Assert.Equal(typed.FontSize * 24, typed.Width!.Value, 3);

            board.AddText(LongText, new Point(100, 300)); // colado
            Assert.Equal(typed.Width, Assert.IsType<TextAnnotation>(board.Document.Items[^1]).Width);
            board.AddText("Curto", new Point(100, 500));
            Assert.Null(Assert.IsType<TextAnnotation>(board.Document.Items[^1]).Width);
        }
        finally
        {
            board.Close();
            (BoardWindow.Folder, BoardWindow.AskSaveFailed) = (folder, ask);
        }
    });

    // GIF

    [Fact]
    public void CopyingAnEditedGifCopiesTheWholeAnimation() => Sta.Run(() =>
    {
        var folder = FreshFolder("gif-copiar");
        var file = Path.Combine(folder, $"animado-{Guid.NewGuid():N}.gif");
        File.WriteAllBytes(file, MakeGif());
        var files = new List<string>();
        var images = 0;
        var (setFiles, setImage, version, progress) = (EditorWindow.SetClipboardFiles, EditorWindow.SetClipboardImage, EditorWindow.ClipboardVersion, EditorWindow.GifProgressFrom);
        EditorWindow.SetClipboardFiles = list => files.AddRange(list);
        EditorWindow.SetClipboardImage = (_, _) => images++;
        EditorWindow.ClipboardVersion = () => (uint)(files.Count + images);
        var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
        try
        {
            window.Pause();
            var frames = window.Document.FrameCount;
            Assert.True(frames > 1);

            // Sem mudanças: o próprio arquivo.
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            Assert.Equal(file, Assert.Single(files));

            // Editado: um GIF com todos os quadros e a anotação em todos, e o original fica como estava.
            var before = File.ReadAllBytes(file);
            var (width, height) = window.Document.OutputSize;
            window.Document.Add(new RectangleAnnotation(new Rect(0, 0, width, height), Colors.Blue, 1, ShapeFill.Solid));
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            var copy = files[^1];
            Assert.NotEqual(file, copy);
            Assert.Equal(TempCaptures.Folder, Path.GetDirectoryName(copy));
            Assert.Equal(Path.GetFileName(file), Path.GetFileName(copy));
            var animation = ImageFiles.Load(copy).Animation!;
            Assert.Equal(window.Document.Animation!.Delays, animation.Delays);
            for (var i = 0; i < frames; i++)
            {
                var pixels = animation.Frame(i);
                var at = (height / 2 * width + width / 2) * 4;
                Assert.Equal((255, 0, 0), ((int)pixels.Bgra[at], (int)pixels.Bgra[at + 1], (int)pixels.Bgra[at + 2]));
            }
            Assert.Equal(before, File.ReadAllBytes(file));
            Assert.True(window.HasUnsavedChanges); // copiar um GIF não é salvar
            Assert.Equal(0, images);

            // De novo, sem mudar nada: o mesmo arquivo. Mudou: outro, com o anterior intacto.
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            Assert.Equal(copy, files[^1]);
            window.Document.Add(new RectangleAnnotation(new Rect(0, 0, 2, 2), Colors.Red, 1, ShapeFill.Solid));
            EditorWindow.GifProgressFrom = 0; // também pela janela do andamento, a dos GIFs grandes
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            Assert.NotEqual(copy, files[^1]);
            Assert.Equal(EditorWindow.EncodeGif(window.Document), File.ReadAllBytes(files[^1]));
            File.Delete(files[^1]);
            File.Delete(copy);

            // Cancelar no andamento não mexe na área de transferência.
            window.Document.Add(new RectangleAnnotation(new Rect(2, 2, 2, 2), Colors.Red, 1, ShapeFill.Solid));
            var count = files.Count;
            GifProgressDialog.FrameDone = (dialog, _) => dialog.Cancel();
            window.HandleKeyPress(Key.C, ModifierKeys.Control);
            GifProgressDialog.FrameDone = null;
            Assert.Equal(count, files.Count);

            // Só o quadro mostrado, pelo clique direito.
            window.CopyShownFrame();
            Assert.Equal(1, images);
        }
        finally
        {
            GifProgressDialog.FrameDone = null;
            window.CloseWithoutSaving();
            (EditorWindow.SetClipboardFiles, EditorWindow.SetClipboardImage, EditorWindow.ClipboardVersion, EditorWindow.GifProgressFrom) = (setFiles, setImage, version, progress);
        }
    });

    [Fact]
    public void SaveAndCloseCopiesTheSavedGif() => Sta.Run(() =>
    {
        var folder = FreshFolder("gif-salvar-fechar");
        var file = Path.Combine(folder, "gravado.gif");
        File.WriteAllBytes(file, MakeGif());
        var files = new List<string>();
        var (setFiles, setImage, save) = (EditorWindow.SetClipboardFiles, EditorWindow.SetClipboardImage, EditorWindow.SaveFolder);
        EditorWindow.SetClipboardFiles = list => files.AddRange(list);
        EditorWindow.SetClipboardImage = (_, _) => Assert.Fail("copiou uma imagem parada");
        EditorWindow.SaveFolder = folder; // uma gravação do Visor: salva sem perguntar
        var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
        var closed = false;
        try
        {
            window.Pause();
            window.Document.Add(new RectangleAnnotation(new Rect(0, 0, 3, 3), Colors.Blue, 1, ShapeFill.Solid));
            var expected = EditorWindow.EncodeGif(window.Document);
            window.SaveAndClose();
            closed = !window.IsVisible;
            Assert.True(closed);
            Assert.Equal(file, Assert.Single(files));
            Assert.Equal(expected, File.ReadAllBytes(file));
        }
        finally
        {
            if (!closed)
                window.CloseWithoutSaving();
            (EditorWindow.SetClipboardFiles, EditorWindow.SetClipboardImage, EditorWindow.SaveFolder) = (setFiles, setImage, save);
        }
    });
}
