using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Output;
using Visor.Selection;
using Visor.Settings;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>
/// Pedidos de 23/11/2026: reconhecer áreas na seleção, "Salvar e fechar", 1 na seleção, teclas das ferramentas nas
/// configurações e o texto (cantos mudam a letra, mover com a própria ferramenta de texto, alças da caixa de digitação).
/// </summary>
[Collection(WindowTests.Name)]
public class RequestsNovemberTests
{
    // Reconhecer áreas

    /// <summary>
    /// Uma "tela" de 600 × 400: fundo branco, um cartão cinza (60, 50)–(460, 330) e, dentro dele, um botão azul
    /// (120, 120)–(280, 170) com uma "letra" branca de 4 × 10 no meio. Fora disso, um quadrado de ruído (uma foto).
    /// </summary>
    private static (byte[] Pixels, PixelRect Bounds) FakeScreen()
    {
        const int width = 600, height = 400;
        var pixels = new byte[width * height * 4];
        void Paint(int x0, int y0, int x1, int y1, byte r, byte g, byte b)
        {
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var i = (y * width + x) * 4;
                    (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (b, g, r, 255);
                }
        }
        Paint(0, 0, width, height, 255, 255, 255);
        Paint(60, 50, 460, 330, 230, 230, 230);
        Paint(120, 120, 280, 170, 30, 100, 220);
        Paint(198, 140, 202, 150, 255, 255, 255); // uma letra fina, como as de verdade
        var random = new Random(7);
        for (var y = 200; y < 300; y++)
            for (var x = 480; x < 580; x++)
            {
                var v = (byte)random.Next(256);
                Paint(x, y, x + 1, y + 1, v, (byte)(255 - v), (byte)random.Next(256));
            }
        return (pixels, new PixelRect(0, 0, width, height));
    }

    [Fact]
    public void SmartAreaFindsTheButtonThenTheCardAroundTheMouse()
    {
        var (pixels, bounds) = FakeScreen();
        var smart = new SmartArea(pixels, bounds);

        // Em cima da "letra" do botão: a cor que domina em volta é o azul, e o botão vem primeiro.
        var areas = smart.Find(199, 144, bounds);
        Assert.Equal([new PixelRect(120, 120, 160, 50), new PixelRect(60, 50, 400, 280)], areas);

        // No cartão, fora do botão: só o cartão (o fundo branco é quase a tela toda: fica para o encaixe da janela).
        Assert.Equal([new PixelRect(60, 50, 400, 280)], smart.Find(80, 300, bounds));

        // Na "foto" não há área de uma cor.
        Assert.Empty(smart.Find(530, 250, bounds));

        // Dentro de uma janela menor que a tela, o que passa dela não conta.
        Assert.Equal([new PixelRect(120, 120, 160, 50)], smart.Find(150, 130, new PixelRect(100, 100, 220, 100)));
    }

    [Fact]
    public void SelectionClicksTheRecognizedAreaAndTheWheelGrowsIt()
    {
        Sta.Run(() =>
        {
            var (pixels, bounds) = FakeScreen();
            var monitor = new MonitorInfo(bounds, bounds, true, 1.0);
            var window = new WindowInfo(new PixelRect(20, 20, 560, 360), "Janela", "Teste");
            var snapshot = ScreenSnapshot.FromPixels(bounds, pixels, [monitor], [window]);
            var smart = SelectionSession.SmartAreas;
            try
            {
                SelectionSession.SmartAreas = true;
                var surface = new OverlaySurface(SelectionSession.CreateDetached(snapshot, SelectionMode.Area), monitor, (150, 130));
                Assert.Equal(new PixelRect(120, 120, 160, 50), surface.HoverArea); // o botão
                surface.ChangeLevel(1);
                Assert.Equal(new PixelRect(60, 50, 400, 280), surface.HoverArea);  // o cartão
                surface.ChangeLevel(1);
                Assert.Equal(window.Bounds, surface.HoverArea);                    // a janela
                surface.ChangeLevel(1);
                Assert.Equal(bounds, surface.HoverArea);                           // a tela
                surface.ChangeLevel(1);
                Assert.Equal(bounds, surface.HoverArea);                           // não passa da tela
                surface.ChangeLevel(-9);
                Assert.Equal(new PixelRect(120, 120, 160, 50), surface.HoverArea);

                // Desligado nas configurações: o clique pega a janela, como antes.
                SelectionSession.SmartAreas = false;
                var plain = new OverlaySurface(SelectionSession.CreateDetached(snapshot, SelectionMode.Area), monitor, (150, 130));
                Assert.Empty(plain.Areas);
                Assert.Equal(window.Bounds, plain.HoverArea);
            }
            finally
            {
                SelectionSession.SmartAreas = smart;
            }
        });
    }

    // Teclas das ferramentas

    [Fact]
    public void ToolKeysAreRepairedFromSettings()
    {
        var json = """
            { "toolKeys": { "select": ["v", "Ctrl+A", "1", "2"], "rectangle": ["V", "r"], "inventada": ["X"] } }
            """;
        var settings = AppSettings.Parse(json, out var rewrite);
        Assert.True(rewrite);
        Assert.Equal(["V", "1"], settings.ToolKeys["select"]);       // minúscula vira maiúscula; inválida sai; até duas
        Assert.Equal(["R"], settings.ToolKeys["rectangle"]);         // o V já é da seleção
        Assert.False(settings.ToolKeys.ContainsKey("inventada"));
        Assert.Equal(["T"], settings.ToolKeys["text"]);              // a que faltava vem de fábrica
        Assert.Equal(["1", "V"], new AppSettings().ToolKeys["select"]);
        Assert.Equal("1 ou V", EditorShortcuts.Describe(EditorShortcuts.Defaults(), "select"));
    }

    [Fact]
    public void OneIsTheSelectionAndToolKeysCanChange()
    {
        Sta.Run(() =>
        {
            var saved = EditorWindow.ToolShortcuts;
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                Assert.Equal(EditorTool.Arrow, canvas.Tool);               // captura começa na seta
                Assert.True(window.HandleKeyPress(Key.D1, ModifierKeys.None));
                Assert.Equal(EditorTool.Select, canvas.Tool);              // 1 = seleção, não a cor
                window.HandleKeyPress(Key.R, ModifierKeys.None);
                window.HandleKeyPress(Key.NumPad1, ModifierKeys.None);
                Assert.Equal(EditorTool.Select, canvas.Tool);
                window.HandleKeyPress(Key.D3, ModifierKeys.None);          // os outros números continuam nas cores
                Assert.Equal(EditorPalette.Swatches[2], canvas.Color);

                var custom = EditorShortcuts.Defaults();
                custom["select"] = ["V"];
                custom["rectangle"] = ["Q", "1"];
                EditorWindow.ToolShortcuts = custom;
                window.HandleKeyPress(Key.Q, ModifierKeys.None);
                Assert.Equal(EditorTool.Rectangle, canvas.Tool);
                window.HandleKeyPress(Key.V, ModifierKeys.None);
                window.HandleKeyPress(Key.D1, ModifierKeys.None);
                Assert.Equal(EditorTool.Rectangle, canvas.Tool);

                custom["rectangle"] = ["R"];                               // sem ferramenta no 1, ele volta à 1ª cor
                EditorWindow.ToolShortcuts = custom;
                window.HandleKeyPress(Key.D1, ModifierKeys.None);
                Assert.Equal(EditorPalette.Swatches[0], canvas.Color);
            }
            finally
            {
                EditorWindow.ToolShortcuts = saved;
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void SettingsRecordToolKeysAndMoveARepeatedOne()
    {
        Sta.Run(() =>
        {
            var settings = new AppSettings();
            AppSettings? applied = null;
            var window = SettingsWindow.CreateForTest(settings, new SettingsHost(s =>
            {
                applied = s;
                return [];
            }, () => { }, false, _ => { }, _ => { }));
            var boxes = window.ToolKeyBoxes;
            var text = boxes.First(b => b.Tool == "text").Box;
            text.StartRecording();
            Assert.True(text.Press(Key.LeftCtrl, ModifierKeys.Control)); // modificador sozinho não grava nada
            Assert.True(text.Press(Key.A, ModifierKeys.Control));        // com Ctrl, não vale
            Assert.Equal("T", text.Value);
            Assert.True(text.Press(Key.V, ModifierKeys.None));
            Assert.Equal("V", text.Value);
            Assert.NotNull(applied);
            Assert.Equal(["V"], settings.ToolKeys["text"]);
            Assert.Equal(["1"], settings.ToolKeys["select"]);            // o V saiu da seleção
            window.Close();
        });
    }

    // Salvar e fechar

    [Fact]
    public void SaveButtonSavesAndCloses()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("salvar-e-fechar");
            var path = Path.Combine(folder, "captura.png");
            File.WriteAllBytes(path, CaptureOutput.EncodePng(EditorWindowTests.SampleImage()));
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), path));
            var closed = false;
            window.Closed += (_, _) => closed = true;
            EditorPolishTests.Drag(window.Surface, 600, 600, 800, 420);
            var before = File.GetLastWriteTimeUtc(path);
            var copied = new List<byte[]>();
            var original = EditorWindow.SetClipboardImage;
            EditorWindow.SetClipboardImage = (_, png) => copied.Add(png);
            try
            {
                window.SaveAndClose();
                EditorWindowTests.Pump();
            }
            finally
            {
                EditorWindow.SetClipboardImage = original;
            }
            Assert.True(closed);
            Assert.True(File.GetLastWriteTimeUtc(path) >= before);
            var saved = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.Equal(EditorWindowTests.SampleImage().PixelWidth, saved.PixelWidth);
            // A versão editada (com a anotação) foi copiada, igual à gravada.
            var png = Assert.Single(copied);
            Assert.Equal(Bgra32Of(saved), Bgra32Of(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)));
            Assert.NotEqual(Bgra32Of(EditorWindowTests.SampleImage()), Bgra32Of(saved));
        });
    }

    [Fact]
    public void SaveButtonStaysOpenWhenCopyFails()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("salvar-e-fechar-ocupada");
            var path = Path.Combine(folder, "captura.png");
            File.WriteAllBytes(path, CaptureOutput.EncodePng(EditorWindowTests.SampleImage()));
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), path));
            var closed = false;
            window.Closed += (_, _) => closed = true;
            EditorPolishTests.Drag(window.Surface, 600, 600, 800, 420);
            var original = EditorWindow.SetClipboardImage;
            EditorWindow.SetClipboardImage = (_, _) => throw new System.ComponentModel.Win32Exception(5);
            try
            {
                window.SaveAndClose();
                EditorWindowTests.Pump();
                Assert.False(closed);
                Assert.False(window.HasUnsavedChanges); // salvou mesmo assim
            }
            finally
            {
                EditorWindow.SetClipboardImage = original;
                window.Close();
            }
        });
    }

    private static byte[] Bgra32Of(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var data = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(data, converted.PixelWidth * 4, 0);
        return data;
    }

    // Texto

    [Fact]
    public void TextToolMovesATextByDraggingAndEditsOnClick()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                window.HandleKeyPress(Key.T, ModifierKeys.None);
                canvas.PointerDown(new Point(300, 500));
                EditorWindowTests.Pump();
                window.ActiveTextBox!.Text = "Mover";
                window.CommitText();
                var text = (TextAnnotation)document.Annotations[0];
                var middle = new Point(text.Bounds.X + text.Bounds.Width / 2, text.Bounds.Y + text.Bounds.Height / 2);

                // Arrastar com a ferramenta de texto move, sem abrir a caixa.
                EditorPolishTests.Drag(canvas, middle.X, middle.Y, middle.X + 120, middle.Y - 40);
                Assert.Null(window.ActiveTextBox);
                var moved = (TextAnnotation)document.Annotations[0];
                Assert.True((moved.Position - (text.Position + new Vector(120, -40))).Length < 0.01, $"moveu para {moved.Position}");
                Assert.Equal(EditorTool.Text, canvas.Tool);

                // Um clique (sem arrastar) edita.
                var at = new Point(middle.X + 120, middle.Y - 40);
                canvas.PointerDown(at);
                canvas.PointerMove(at + new Vector(1, 0), shift: false); // tremida do mouse não é arrasto
                canvas.PointerUp();
                EditorWindowTests.Pump();
                Assert.Equal("Mover", window.ActiveTextBox?.Text);
                window.CommitText();
                Assert.Equal(moved, document.Annotations[0]);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void PenSmoothsTheShakeAndEndsWhereTheMouseStopped()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                window.HandleKeyPress(Key.D, ModifierKeys.None);
                // Uma linha reta em y = 500 com a mão tremendo 4 px para cima e para baixo.
                double Shake(int level)
                {
                    EditorCanvas.PenSmoothing = level;
                    canvas.PointerDown(new Point(100, 500));
                    for (var i = 1; i <= 60; i++)
                        canvas.PointerMove(new Point(100 + i * 8, 500 + (i % 2 == 0 ? 4 : -4)), shift: false);
                    canvas.PointerMove(new Point(600, 500), shift: false);
                    canvas.PointerUp();
                    var stroke = (FreehandAnnotation)window.Document.Annotations[^1];
                    Assert.Equal(new Point(600, 500), stroke.Points[^1]); // termina onde o mouse soltou
                    return stroke.Points.Skip(5).SkipLast(2).Max(q => Math.Abs(q.Y - 500));
                }
                var raw = Shake(0);
                var smooth = Shake(2);
                Assert.InRange(raw, 3.5, 4.5);
                Assert.True(smooth < raw / 2, $"suavizado {smooth:0.00} px, sem {raw:0.00} px");
            }
            finally
            {
                EditorCanvas.PenSmoothing = 2;
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void EveryTextCornerScalesTheLetterAndTheOppositeStays()
    {
        Sta.Run(() =>
        {
            var text = new TextAnnotation(new Point(100, 100), "Texto", System.Windows.Media.Colors.Red, 40);
            Assert.Equal(6, AnnotationHandles.Of(text).Count); // os quatro cantos e os dois lados
            var b = text.Bounds;
            var doubled = (TextAnnotation)AnnotationHandles.Drag(text, Handle.TopLeft, b.TopLeft - (b.BottomRight - b.TopLeft), shift: false, snap: 1);
            Assert.InRange(doubled.FontSize, 79, 81);
            Assert.True((doubled.Bounds.BottomRight - b.BottomRight).Length < 0.01, "o canto de baixo à direita fica parado");
            var half = (TextAnnotation)AnnotationHandles.Drag(text, Handle.BottomLeft, b.BottomLeft + (b.TopRight - b.BottomLeft) * 0.5, shift: false, snap: 1);
            Assert.InRange(half.FontSize, 19.5, 20.5);
            Assert.True((half.Bounds.TopRight - b.TopRight).Length < 0.01, "o canto de cima à direita fica parado");
            Assert.Null(half.Width); // o canto não fixa a largura
        });
    }

    [Fact]
    public void TextSidesChangeTheWidthAndTheLinesWrap()
    {
        Sta.Run(() =>
        {
            var text = new TextAnnotation(new Point(100, 100), "Uma frase com várias palavras", System.Windows.Media.Colors.Red, 30);
            var b = text.Bounds;
            // O lado direito puxado até um terço: a letra fica, a caixa estreita e o texto desce em mais linhas.
            var narrow = (TextAnnotation)AnnotationHandles.Drag(text, Handle.Right, new Point(b.Left + b.Width / 3, b.Top + b.Height / 2), shift: false, snap: 1);
            Assert.Equal(30, narrow.FontSize);
            Assert.NotNull(narrow.Width);
            Assert.True(narrow.Bounds.Width < b.Width * 0.45, $"largura {narrow.Bounds.Width} de {b.Width}");
            Assert.True(narrow.Bounds.Height > b.Height * 2.5, $"altura {narrow.Bounds.Height} de {b.Height}: não quebrou");
            Assert.Equal(b.Left, narrow.Bounds.Left, 3); // o lado esquerdo fica

            // O lado esquerdo deixa o direito parado.
            var fromLeft = (TextAnnotation)AnnotationHandles.Drag(text, Handle.Left, new Point(b.Right - b.Width / 3, b.Top), shift: false, snap: 1);
            Assert.Equal(b.Right, fromLeft.Bounds.Right, 3);
            Assert.True(fromLeft.Bounds.Height > b.Height * 2.5);

            // Nunca mais estreita que uma letra e meia; a largura vai junto com a letra no canto.
            var tiny = (TextAnnotation)AnnotationHandles.Drag(text, Handle.Right, new Point(b.Left - 500, b.Top), shift: false, snap: 1);
            Assert.Equal(tiny.MinWidth, tiny.Width);
            var nb = narrow.Bounds;
            var bigger = (TextAnnotation)AnnotationHandles.Drag(narrow, Handle.BottomRight, nb.BottomRight + (nb.BottomRight - nb.TopLeft), shift: false, snap: 1);
            Assert.InRange(bigger.Width!.Value / narrow.Width!.Value, 1.95, 2.05);
            Assert.InRange(bigger.Bounds.Height / nb.Height, 1.9, 2.1); // as mesmas linhas
        });
    }

    [Fact]
    public void TypedTextHasGripsToMoveAndResize()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                window.HandleKeyPress(Key.T, ModifierKeys.None);
                canvas.PointerDown(new Point(300, 500));
                EditorWindowTests.Pump();
                var box = window.ActiveTextBox!;
                box.Text = "Alças";
                EditorWindowTests.Pump();
                Assert.Equal(7, window.TextGrips.Count); // mover, os quatro cantos e os dois lados
                window.MoveTypedText(box, new Point(420, 380));
                var size = EditorPalette.TextSize[canvas.SizeLevel];
                var diagonal = window.TypedBox(box);
                var width = window.TypedWidth(box);
                Assert.Equal(TextWrapping.NoWrap, box.TextWrapping); // sem largura, a caixa segue o texto
                // O canto de baixo à direita puxado o tamanho da caixa: a letra dobra, o de cima à esquerda fica.
                window.ScaleTypedText(box, Handle.BottomRight, new Point(420, 380), size, width, diagonal, diagonal);
                EditorWindowTests.Pump();
                // A conta pelo canto de cima à esquerda, puxado de volta até a metade: a letra volta, e o de baixo à direita fica.
                var grown = window.TypedBox(box);
                var bottomRight = new Point(420, 380) + grown;
                window.ScaleTypedText(box, Handle.TopLeft, new Point(420, 380), size * 2, width, grown, grown / 2);
                Assert.InRange(window.TypedText.Size, size * 0.95, size * 1.05);
                var back = window.TypedText.Position + grown / 2;
                Assert.InRange((back - bottomRight).Length, 0, 1);
                window.ScaleTypedText(box, Handle.BottomRight, new Point(420, 380), size, width, diagonal, diagonal);
                window.CommitText();
                var text = (TextAnnotation)window.Document.Annotations[0];
                Assert.Equal(new Point(420, 380), text.Position);
                Assert.InRange(text.FontSize, size * 1.9, size * 2.1);
                Assert.Null(text.Width); // só a letra mudou: a caixa continua seguindo o texto
                Assert.Empty(window.TextGrips);

                // Clicar no texto edita; o lado direito puxado para a esquerda estreita a caixa, e as linhas quebram.
                var middle = new Point(text.Bounds.X + text.Bounds.Width / 2, text.Bounds.Y + text.Bounds.Height / 2);
                canvas.PointerDown(middle);
                canvas.PointerUp();
                EditorWindowTests.Pump();
                box = window.ActiveTextBox!;
                box.Text = "Uma frase de teste"; // cabe até a borda da imagem: começa numa linha só
                EditorWindowTests.Pump();
                var oneLine = box.ActualHeight;
                width = window.TypedWidth(box);
                window.WidenTypedText(box, Handle.Right, text.Position, width, -width * 0.7);
                EditorWindowTests.Pump();
                Assert.Equal(TextWrapping.Wrap, box.TextWrapping);
                Assert.True(box.ActualHeight > oneLine * 1.8, $"a caixa não quebrou ({box.ActualHeight} de {oneLine})");
                Assert.Equal(text.Position, window.TypedText.Position); // o lado esquerdo fica
                window.CommitText();
                var wrapped = (TextAnnotation)window.Document.Annotations[0];
                Assert.Equal(width * 0.3, wrapped.Width!.Value, 3);
                Assert.Equal(text.FontSize, wrapped.FontSize);
                Assert.True(wrapped.Bounds.Height > text.Bounds.Height * 1.8, "o texto pronto quebra como a caixa");

                // O lado esquerdo puxado para a esquerda alarga e deixa o direito parado.
                canvas.PointerDown(new Point(wrapped.Bounds.X + 20, wrapped.Bounds.Y + wrapped.Bounds.Height / 2)); // longe da alça do lado
                canvas.PointerUp();
                EditorWindowTests.Pump();
                box = window.ActiveTextBox!;
                Assert.Equal(wrapped.Width, window.TypedWidth(box)); // reabrir mantém a largura
                window.WidenTypedText(box, Handle.Left, wrapped.Position, wrapped.Width!.Value, -40);
                window.CommitText();
                var wider = (TextAnnotation)window.Document.Annotations[0];
                Assert.Equal(wrapped.Width!.Value + 40, wider.Width!.Value, 3);
                Assert.Equal(wrapped.Position.X - 40, wider.Position.X, 3);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }
}
