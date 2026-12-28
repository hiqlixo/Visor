using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Output;
using Visor.Recognition;
using Visor.Settings;
using static Visor.Tests.EditorPolishTests;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>
/// O que veio da comparação com o Shottr (03/11/2026): fechar copiando, copiar um trecho, caneta,
/// formas cheias, desfoque, seta de duas pontas, copiar/colar/duplicar anotações, cor própria,
/// número do contador, força do holofote e o OCR que junta as linhas.
/// </summary>
[Collection(WindowTests.Name)]
public class ShottrFeaturesTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Visor-testes");
    private static readonly Color Red = EditorPalette.Swatches[0];

    [Fact]
    public void ClosingAnEditedCaptureCopiesItAndCanAlsoSaveIt()
    {
        Sta.Run(() =>
        {
            var copied = FakeClipboard(out var restore);
            try
            {
                // Captura sem arquivo: fechar com uma seta desenhada copia a imagem editada, sem perguntar.
                var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
                Drag(window.Surface, 600, 600, 800, 420);
                Assert.True(window.HasUnsavedChanges);
                window.Close();
                EditorWindowTests.Pump();
                Assert.False(window.IsVisible);
                var image = Assert.Single(copied);
                Assert.Equal(1200, image.PixelWidth);

                // "Copiar e salvar": a captura da pasta fica com a seta.
                Directory.CreateDirectory(Folder);
                var file = Path.Combine(Folder, "fechar-salva.png");
                File.WriteAllBytes(file, CaptureOutput.EncodePng(EditorWindowTests.SampleImage()));
                EditorWindow.CloseAction = AppSettings.CloseCopyAndSave;
                window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), file));
                Assert.True(window.IsCapture);
                Drag(window.Surface, 100, 450, 400, 450);
                window.Close();
                EditorWindowTests.Pump();
                Assert.False(window.IsVisible);
                Assert.Equal(2, copied.Count);
                Assert.Equal(Red, PixelOf(Decode(file), 250, 450));

                // Foto do PC: não é captura, então fechar continua perguntando (não testado aqui: a pergunta é uma janela).
                window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), @"C:\Fotos\viagem.png"));
                Assert.False(window.IsCapture);
                // Nela, copiar não conta como salvar: a edição continua por salvar, e fechar ou ← → perguntam.
                // (A ferramenta inicial de uma foto é a seleção, e arrastar só marcaria um trecho: gira, então.)
                window.HandleKeyPress(Key.R, ModifierKeys.Control);
                window.HandleKeyPress(Key.C, ModifierKeys.Control);
                Assert.Equal(3, copied.Count);
                Assert.True(window.HasUnsavedChanges);
                window.CloseWithoutSaving();

                // Numa captura, copiar é usar (como no Shottr): já não há o que perguntar.
                window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
                Drag(window.Surface, 100, 300, 400, 300);
                window.HandleKeyPress(Key.C, ModifierKeys.Control);
                Assert.False(window.HasUnsavedChanges);
                window.CloseWithoutSaving();
            }
            finally
            {
                EditorWindow.CloseAction = AppSettings.CloseCopy;
                restore();
            }
        });
    }

    [Fact]
    public void AMarkedAreaIsCopiedReadOrCroppedWithoutCroppingFirst()
    {
        Sta.Run(() =>
        {
            var copied = FakeClipboard(out var restore);
            var texts = new List<string>();
            var originalText = EditorWindow.SetClipboardText;
            EditorWindow.SetClipboardText = texts.Add;
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                window.HandleKeyPress(Key.V, ModifierKeys.None);
                Drag(canvas, 60, 420, 600, 540); // no vazio, com a seleção: marca um trecho
                Assert.Equal(new Rect(60, 420, 540, 120), canvas.Area);
                Assert.Equal(Visibility.Visible, window.HintBar.Visibility);
                EditorWindowTests.SaveWindow(window, "editor-trecho.png");

                window.HandleKeyPress(Key.C, ModifierKeys.Control);
                var part = Assert.Single(copied);
                Assert.Equal((540, 120), (part.PixelWidth, part.PixelHeight));
                Assert.Equal(document.Pixels.Full, document.Crop); // copiar não recorta

                // Ctrl+Shift+C com um trecho marcado lê ele direto, sem pedir outra área.
                Drag(canvas, 30, 92, 560, 172);
                window.HandleKeyPress(Key.C, ModifierKeys.Control | ModifierKeys.Shift);
                Assert.False(canvas.IsPicking);
                WaitUntil(() => window.RecognizedText is not null);
                Assert.Contains("Linha 1", window.RecognizedText);
                Assert.Contains("Linha 2", window.RecognizedText);
                Assert.DoesNotContain("Linha 5", window.RecognizedText);

                // Enter recorta no trecho; Esc desmarca sem recortar.
                window.HandleKeyPress(Key.Enter, ModifierKeys.None);
                Assert.Equal(new PixelRect(30, 92, 530, 80), document.Crop);
                Assert.Null(canvas.Area);
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Drag(canvas, 60, 420, 600, 540);
                window.HandleKeyPress(Key.Escape, ModifierKeys.None);
                Assert.Null(canvas.Area);
                Assert.True(window.IsVisible);
                Assert.Equal(document.Pixels.Full, document.Crop);
            }
            finally
            {
                EditorWindow.SetClipboardText = originalText;
                restore();
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void ThePenDrawsASmoothLightStrokeAndAClickMakesADot()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                EditorCanvas.PenSmoothing = 0; // os pontos conferidos são os do mouse (a suavização tem teste próprio)
                window.HandleKeyPress(Key.D, ModifierKeys.None);
                window.HandleKeyPress(Key.OemPlus, ModifierKeys.None); // traço grosso: o pixel conferido fica longe da borda
                Assert.Equal(EditorTool.Pen, canvas.Tool);
                Point At(int i) => new(100 + i * 5, 600 + 20 * Math.Sin(i / 5.0) + (i % 2 == 0 ? 0.3 : -0.3));
                canvas.PointerDown(At(0));
                for (var i = 1; i <= 80; i++)
                    canvas.PointerMove(At(i), shift: false);
                canvas.PointerUp();
                EditorWindowTests.Pump();

                var stroke = Assert.IsType<FreehandAnnotation>(Assert.Single(document.Annotations));
                Assert.InRange(stroke.Points.Length, 3, 60); // o tremido some na simplificação
                Assert.Equal(0, canvas.Selected);
                var rendered = EditorRenderer.Render(document);
                var middle = At(40);
                Assert.True(stroke.HitTest(middle, 1));
                Assert.Equal(Red, PixelOf(rendered, (int)Math.Round(middle.X), (int)Math.Round(middle.Y)));

                // Desenhar começando em cima do risco selecionado faz outro risco, não move o primeiro.
                canvas.PointerDown(middle);
                canvas.PointerMove(middle + new Vector(0, 40), shift: false);
                canvas.PointerMove(middle + new Vector(0, 80), shift: false);
                canvas.PointerUp();
                Assert.Equal(2, document.Annotations.Count);
                Assert.Equal(stroke, document.Annotations[0]);
                document.Undo();

                // Um clique sem arrastar é um ponto.
                canvas.PointerDown(new Point(800, 640));
                canvas.PointerUp();
                var dot = Assert.IsType<FreehandAnnotation>(document.Annotations[^1]);
                Assert.Single(dot.Points);
                Assert.Equal(Red, PixelOf(EditorRenderer.Render(document), 800, 640));
                EditorWindowTests.SaveWindow(window, "editor-caneta.png");
            }
            finally
            {
                EditorCanvas.PenSmoothing = 2;
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void ShapesFillArrowsGetTwoHeadsAndTheLineIsAnArrowStyle()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;

                window.HandleKeyPress(Key.R, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.FillOptions.Visibility);
                window.SetFill(ShapeFill.Solid);
                Drag(canvas, 100, 450, 300, 550);
                Assert.Equal(ShapeFill.Solid, ((RectangleAnnotation)document.Annotations[0]).Fill);
                Assert.Equal(Red, PixelOf(EditorRenderer.Render(document), 200, 500));
                EditorWindowTests.SaveWindow(window, "editor-opcoes-forma.png");

                // A opção vale para a selecionada (a recém-desenhada) e para as próximas.
                window.SetFill(ShapeFill.Translucent);
                Assert.Equal(ShapeFill.Translucent, ((RectangleAnnotation)document.Annotations[0]).Fill);
                var veil = PixelOf(EditorRenderer.Render(document), 200, 500);
                Assert.True(veil.R > 230 && veil.G < 220, $"translúcido: {veil}");
                window.HandleKeyPress(Key.E, ModifierKeys.None);
                Drag(canvas, 350, 450, 500, 550);
                Assert.Equal(ShapeFill.Translucent, ((EllipseAnnotation)document.Annotations[1]).Fill);

                // Seta de duas pontas: cabeça também na ponta de trás.
                window.HandleKeyPress(Key.A, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.ArrowOptions.Visibility);
                window.SetArrowEnds(ArrowEnds.Both);
                Drag(canvas, 400, 640, 700, 640);
                var arrow = (ArrowAnnotation)document.Annotations[2];
                Assert.True(arrow.BothEnds);
                Assert.Equal(Red, PixelOf(EditorRenderer.Render(document), 412, 643));
                EditorWindowTests.SaveWindow(window, "editor-opcoes-seta.png");

                // L: a mesma ferramenta, sem ponta. Trocar a opção com a linha selecionada vira seta.
                window.HandleKeyPress(Key.L, ModifierKeys.None);
                Assert.Equal(EditorTool.Arrow, canvas.Tool);
                Drag(canvas, 750, 600, 1000, 650);
                Assert.IsType<LineAnnotation>(document.Annotations[3]);
                window.SetArrowEnds(ArrowEnds.One);
                var converted = Assert.IsType<ArrowAnnotation>(document.Annotations[3]);
                Assert.False(converted.BothEnds);
                Assert.Equal(new Point(1000, 650), converted.To);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void BlurHidesTheTextAndTextOnlyKeepsTheBackgroundSharp()
    {
        Sta.Run(() =>
        {
            var pixels = ImagePixels.From(EditorWindowTests.SampleImage());
            var region = new PixelRect(40, 95, 600, 30); // "Linha 1: …" e fundo liso depois do fim da frase
            static int Darkest(BitmapSource image, int width)
            {
                var data = Bgra(image);
                var darkest = 255;
                for (var x = 0; x < width; x++)
                {
                    for (var y = 0; y < image.PixelHeight; y++)
                        darkest = Math.Min(darkest, data[(y * image.PixelWidth + x) * 4 + 1]);
                }
                return darkest;
            }
            Assert.True(Darkest(pixels.Crop(region).Bitmap, 450) < 130); // a letra é cinza-escura

            var blurred = pixels.Blur(region, 8);
            Assert.True(Darkest(blurred, 450) > 170, "o desfoque deixou a letra legível");

            var textOnly = pixels.Blur(region, 8, textOnly: true);
            Assert.True(Darkest(textOnly, 450) > 160, "só o texto: a letra continua legível");
            Assert.Equal(PixelOf(pixels.Crop(region).Bitmap, 585, 15), PixelOf(textOnly, 585, 15)); // fundo longe da frase: igual

            var blocks = pixels.Pixelate(region, 12, textOnly: true);
            Assert.Equal(PixelOf(pixels.Crop(region).Bitmap, 585, 15), PixelOf(blocks, 585, 15));
            Assert.Equal(PixelOf(blocks, 24, 12), PixelOf(blocks, 30, 18)); // mesmo bloco, sobre a letra

            // Pela barra: P desfoca, "só o texto" vale para a selecionada e a troca de modo mantém isso.
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var document = window.Document;
                window.HandleKeyPress(Key.P, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.HideOptions.Visibility);
                window.SetHideMode(HideMode.Blur);
                Drag(window.Surface, 40, 135, 640, 165);
                Assert.IsType<BlurAnnotation>(document.Annotations[0]);
                window.SetTextOnly(true);
                Assert.True(((BlurAnnotation)document.Annotations[0]).TextOnly);
                EditorWindowTests.SaveWindow(window, "editor-opcoes-esconder.png");
                window.SetHideMode(HideMode.Pixelate);
                var pixelated = Assert.IsType<PixelateAnnotation>(document.Annotations[0]);
                Assert.True(pixelated.TextOnly);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void AnnotationsAreDuplicatedCopiedAndPasted()
    {
        Sta.Run(() =>
        {
            var copied = FakeClipboard(out var restore);
            var thread = Environment.CurrentManagedThreadId;
            uint version = 0xC0FFEE00;
            var originalVersion = EditorWindow.ClipboardVersion;
            EditorWindow.ClipboardVersion = () => Environment.CurrentManagedThreadId == thread ? version : originalVersion();
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                var step = 16 / canvas.DipsPerPixel;
                window.HandleKeyPress(Key.R, ModifierKeys.None);
                Drag(canvas, 100, 450, 300, 550);

                // Alt + arrastar pela borda (longe das alças): a cópia vai, o original fica.
                window.HandleKeyPress(Key.V, ModifierKeys.None);
                canvas.PointerDown(new Point(100, 470), duplicate: true);
                canvas.PointerMove(new Point(150, 490), shift: false);
                canvas.PointerUp();
                Assert.Equal(new Rect(100, 450, 200, 100), ((RectangleAnnotation)document.Annotations[0]).Rect);
                Assert.Equal(new Rect(150, 470, 200, 100), ((RectangleAnnotation)document.Annotations[1]).Rect);
                Assert.Equal(1, canvas.Selected);

                // Ctrl+D duplica a selecionada um passo para o lado.
                window.HandleKeyPress(Key.D, ModifierKeys.Control);
                Assert.Equal(new Rect(150 + step, 470 + step, 200, 100), ((RectangleAnnotation)document.Annotations[2]).Rect);
                Assert.Equal(2, canvas.Selected);

                // Ctrl+C com ela selecionada copia a imagem (para os outros programas) e a anotação (para o Ctrl+V daqui).
                window.HandleKeyPress(Key.C, ModifierKeys.Control);
                Assert.Single(copied);
                window.HandleKeyPress(Key.V, ModifierKeys.Control);
                window.HandleKeyPress(Key.V, ModifierKeys.Control);
                Assert.Equal(5, document.Annotations.Count);
                Near(new Rect(150 + 2 * step, 470 + 2 * step, 200, 100), ((RectangleAnnotation)document.Annotations[3]).Rect);
                Near(new Rect(150 + 3 * step, 470 + 3 * step, 200, 100), ((RectangleAnnotation)document.Annotations[4]).Rect);

                // Outro programa copiou algo: o Ctrl+V já não é a anotação.
                version++;
                window.HandleKeyPress(Key.V, ModifierKeys.Control);
                Assert.True(document.Annotations.Count == 5 || document.Annotations[^1] is ImageAnnotation);
            }
            finally
            {
                EditorWindow.ClipboardVersion = originalVersion;
                restore();
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void TheSeventhColorComesFromTheImageOrTheCode()
    {
        Sta.Run(() =>
        {
            var original = EditorWindow.CustomColor;
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var steelBlue = Color.FromRgb(70, 130, 180);
                window.PickColorAt(new Point(900, 200)); // o bloco azul do exemplo
                Assert.Equal(steelBlue, EditorWindow.CustomColor);
                Assert.Equal(steelBlue, canvas.Color);
                Drag(canvas, 100, 450, 300, 550);
                Assert.Equal(steelBlue, ((ArrowAnnotation)window.Document.Annotations[0]).Color);

                // A 1ª cor volta ao vermelho (e pinta a selecionada); 7 volta à cor própria. O 1 agora é a seleção.
                window.SetColor(0);
                Assert.Equal(Red, ((ArrowAnnotation)window.Document.Annotations[0]).Color);
                window.HandleKeyPress(Key.D7, ModifierKeys.None);
                Assert.Equal(steelBlue, canvas.Color);

                Assert.Equal(Color.FromRgb(0x1E, 0x88, 0xE5), EditorWindow.ParseHex("#1E88E5"));
                Assert.Equal(Color.FromRgb(0x1E, 0x88, 0xE5), EditorWindow.ParseHex(" 1e88e5 "));
                Assert.Equal(Color.FromRgb(0x11, 0x88, 0xEE), EditorWindow.ParseHex("#18E"));
                Assert.Null(EditorWindow.ParseHex("azul"));

                var panel = window.ColorPanelContent;
                panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                panel.Arrange(new Rect(panel.DesiredSize));
                panel.UpdateLayout();
                var target = new RenderTargetBitmap((int)panel.ActualWidth + 20, (int)panel.ActualHeight + 20, 96, 96, PixelFormats.Pbgra32);
                target.Render(panel);
                SavePng(target, "editor-mais-cores.png");

                // Um código que não existe não muda a cor e deixa o campo vermelho, mesmo com o foco nele; digitar tira o vermelho.
                var field = window.HexBox;
                var border = (Border)field.Template.FindName("Box", field);
                field.Text = "azul";
                Assert.NotEqual(Visor.Ui.Palette.Danger, ((SolidColorBrush)border.BorderBrush).Color);
                window.UseTypedColor();
                Assert.Equal(Visor.Ui.Palette.Danger, ((SolidColorBrush)border.BorderBrush).Color);
                Assert.Equal(steelBlue, canvas.Color);
                var borderTriggers = field.Template.Triggers.OfType<Trigger>()
                    .Where(t => t.Setters.OfType<Setter>().Any(s => s.Property == Border.BorderBrushProperty));
                Assert.Same(FrameworkElement.TagProperty, borderTriggers.Last().Property); // o último ganha do foco
                field.Text = "#1E88E5";
                Assert.NotEqual(Visor.Ui.Palette.Danger, ((SolidColorBrush)border.BorderBrush).Color);
                window.UseTypedColor();
                Assert.Equal(Color.FromRgb(0x1E, 0x88, 0xE5), canvas.Color);
            }
            finally
            {
                EditorWindow.CustomColor = original;
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void TheCounterNumberAndTheSpotlightStrengthComeFromTheBar()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                window.HandleKeyPress(Key.N, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.CounterOptions.Visibility);
                window.StepCounter(1);
                window.StepCounter(1);
                EditorWindowTests.SaveWindow(window, "editor-opcoes-contador.png");
                canvas.PointerDown(new Point(100, 600));
                canvas.PointerDown(new Point(160, 600));
                Assert.Equal([3, 4], document.Annotations.OfType<CounterAnnotation>().Select(c => c.Number));

                // Com um contador selecionado, o número muda nele.
                window.HandleKeyPress(Key.V, ModifierKeys.None);
                canvas.PointerDown(new Point(100, 600));
                canvas.PointerUp();
                window.StepCounter(-1);
                Assert.Equal(2, ((CounterAnnotation)document.Annotations[0]).Number);

                // Holofote: o tamanho da barra é o quanto escurece, e vale para todos.
                window.HandleKeyPress(Key.S, ModifierKeys.None);
                Drag(canvas, 300, 100, 500, 200);
                Drag(canvas, 300, 300, 500, 400);
                var before = PixelOf(EditorRenderer.Render(document), 700, 650);
                window.HandleKeyPress(Key.OemPlus, ModifierKeys.None);
                Assert.All(document.Annotations.OfType<SpotlightAnnotation>(), s => Assert.Equal(2, s.Level));
                var after = PixelOf(EditorRenderer.Render(document), 700, 650);
                Assert.True(after.R < before.R - 30, $"antes {before}, depois {after}");
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void TheBarFitsInHalfOfA2560Screen()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                // Meia tela (1280) e a largura mínima: cabe tudo, com os nomes.
                foreach (var width in new[] { 1280.0, window.MinWidth })
                {
                    window.Width = width;
                    EditorWindowTests.Pump();
                    EditorWindowTests.Pump();
                    AssertFits(width);
                    Assert.Equal(Visibility.Visible, window.CopyLabel.Visibility);
                    Assert.Equal(Visibility.Visible, window.PrintButton.Visibility);
                    Assert.Equal(Visibility.Visible, window.TextButton.Visibility);
                }
                EditorWindowTests.SaveWindow(window, "editor-meia-tela.png");

                // Uma tela menor que o mínimo (um notebook com o Windows ampliado): só os ícones, e nada fica de fora.
                window.MinWidth = 0;
                window.Width = 960;
                EditorWindowTests.Pump();
                EditorWindowTests.Pump();
                AssertFits(960);
                Assert.Equal(Visibility.Collapsed, window.CopyLabel.Visibility);

                void AssertFits(double width)
                {
                    var save = window.SaveButton.TranslatePoint(new Point(window.SaveButton.ActualWidth, 0), window.TopBar).X;
                    Assert.True(save <= window.TopBar.ActualWidth - window.TopBar.Padding.Right + 0.5, $"com {width}: o Salvar termina em {save} de {window.TopBar.ActualWidth}");
                    var tools = window.Tools.TranslatePoint(new Point(window.Tools.ActualWidth, 0), window.TopBar).X;
                    var undo = window.UndoButton.TranslatePoint(new Point(0, 0), window.TopBar).X;
                    Assert.True(tools <= undo, $"com {width}: as ferramentas terminam em {tools} e o Desfazer começa em {undo}");
                }

                // Com espaço, os nomes voltam.
                window.Width = 1700;
                EditorWindowTests.Pump();
                EditorWindowTests.Pump();
                Assert.Equal(Visibility.Visible, window.CopyLabel.Visibility);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void OpeningTheInfoPanelRefitsTheImage()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(Solid(2400, 1600, Colors.SteelBlue), null));
            try
            {
                window.Width = 1360;
                window.Height = 900;
                EditorWindowTests.Pump();
                window.ToggleInfo();
                EditorWindowTests.Pump();
                EditorWindowTests.Pump();
                // Antes a foto ficava no tamanho de antes do painel, e apareciam barras de rolagem.
                Assert.True(window.Scroller.ScrollableWidth <= 0.5 && window.Scroller.ScrollableHeight <= 0.5,
                    $"sobrou para rolar: {window.Scroller.ScrollableWidth} × {window.Scroller.ScrollableHeight}");
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void OcrJoinsTheLinesThatWrappedButKeepsListsAndParagraphs()
    {
        static OcrLineBox Line(string text, double top, double right) => new(text, new Rect(0, top, right, 20));
        var text = TextRecognition.Reflow(
        [
            Line("O paciente apresentou febre alta e dor abdo-", 0, 500),
            Line("minal intensa há três dias, sem melhora com", 25, 490),
            Line("analgésicos.", 50, 120),
            Line("Conduta:", 75, 90),
            Line("• Hemograma completo e PCR, com coleta de urina para", 100, 495),
            Line("urocultura antes do antibiótico", 125, 300),
            Line("• Ultrassonografia de abdome", 150, 280),
            Line("Novo parágrafo depois de um espaço maior, que vai até", 200, 500),
            Line("a margem.", 225, 100),
        ]);
        Assert.Equal(string.Join(Environment.NewLine,
            "O paciente apresentou febre alta e dor abdominal intensa há três dias, sem melhora com analgésicos.",
            "Conduta:",
            "• Hemograma completo e PCR, com coleta de urina para urocultura antes do antibiótico",
            "• Ultrassonografia de abdome",
            "Novo parágrafo depois de um espaço maior, que vai até a margem."), text);
        Assert.Equal("", TextRecognition.Reflow([]));
    }

    [Fact]
    public void NewOptionsGetDefaultsAndTheNewActionsHaveShortcuts()
    {
        var settings = AppSettings.Parse("""{ "saveFolder": "C:\\Capturas", "editorClose": "banana" }""", out var rewrite);
        Assert.True(rewrite);
        Assert.Equal(AppSettings.CloseCopyAndSave, settings.EditorClose);
        Assert.True(settings.OcrJoinLines);
        Assert.False(settings.KeepThumbnail);
        Assert.Equal(["Ctrl+Shift+8"], settings.Hotkeys["paste"]);
        Assert.Equal(["Ctrl+Shift+9"], settings.Hotkeys["editLast"]);
    }

    private static void Near(Rect expected, Rect actual)
    {
        Assert.True(Math.Abs(expected.X - actual.X) < 1e-6 && Math.Abs(expected.Y - actual.Y) < 1e-6
            && Math.Abs(expected.Width - actual.Width) < 1e-6 && Math.Abs(expected.Height - actual.Height) < 1e-6, $"esperado {expected}, veio {actual}");
    }

    /// <summary>Troca o "copiar imagem" do editor por uma lista (só para a thread deste teste).</summary>
    private static List<BitmapSource> FakeClipboard(out Action restore)
    {
        var copied = new List<BitmapSource>();
        var original = EditorWindow.SetClipboardImage;
        var thread = Environment.CurrentManagedThreadId;
        EditorWindow.SetClipboardImage = (image, png) =>
        {
            if (Environment.CurrentManagedThreadId == thread)
                copied.Add(image);
            else
                original(image, png);
        };
        restore = () => EditorWindow.SetClipboardImage = original;
        return copied;
    }

    private static BitmapSource Decode(string file)
    {
        var decoder = BitmapDecoder.Create(new Uri(file), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        return decoder.Frames[0];
    }

    private static byte[] Bgra(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var data = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(data, converted.PixelWidth * 4, 0);
        return data;
    }

    private static Color PixelOf(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static void WaitUntil(Func<bool> condition)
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

    private static void SavePng(BitmapSource image, string name)
    {
        Directory.CreateDirectory(Folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(Folder, name));
        encoder.Save(stream);
    }
}
