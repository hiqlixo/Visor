using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;
using Captura.Editor;
using Captura.Output;
using Captura.Selection;
using Captura.Settings;
using static Captura.Tests.ViewerTests;

namespace Captura.Tests;

/// <summary>
/// O resto do Shottr 1.10 (19/11/2026): na seleção, o zoom de 10× do Z, o ponteiro lento do Ctrl e o L da lupa; o
/// modelo do nome do arquivo; no editor, o Ctrl+clique na área de uma cor, anotar fora da imagem (a tela cresce) e
/// achatar as anotações.
/// </summary>
[Collection(WindowTests.Name)]
public class ShottrTenRestTests
{
    private static readonly Color Red = EditorPalette.Swatches[0];

    // Seleção

    [Fact]
    public void ZoomedCellsMapBackToTheirPixel()
    {
        const int zoom = 10, anchor = 500, size = 1000;
        // Apertar o Z não muda o pixel sob o mouse: a célula dele fica com o meio onde ele estava.
        Assert.Equal(anchor, SelectionMath.Unzoom(anchor, anchor, zoom, size));
        Assert.Equal(anchor - 5, SelectionMath.Zoomed(anchor, anchor, zoom));
        Assert.Equal(anchor, SelectionMath.Unzoom(anchor - 5, anchor, zoom, size));
        Assert.Equal(anchor, SelectionMath.Unzoom(anchor + 4, anchor, zoom, size));
        Assert.Equal(anchor + 1, SelectionMath.Unzoom(anchor + 5, anchor, zoom, size));
        Assert.Equal(anchor - 1, SelectionMath.Unzoom(anchor - 6, anchor, zoom, size));
        for (var image = anchor - 40; image <= anchor + 40; image++)
        {
            var start = SelectionMath.Zoomed(image, anchor, zoom);
            Assert.Equal(image, SelectionMath.Unzoom(start, anchor, zoom, size));
            Assert.Equal(image, SelectionMath.Unzoom(start + zoom - 1, anchor, zoom, size));
        }
        // Na ponta da tela, 30 px antes do ponto ampliado, está o pixel 3 antes dele; nunca passa da imagem.
        Assert.Equal(27, SelectionMath.Unzoom(0, 30, zoom, size));
        Assert.Equal(size - 1, SelectionMath.Unzoom(5000, size - 30, zoom, size));
    }

    [Fact]
    public void SlowPointerMovesAQuarterAndKeepsTheFractions()
    {
        var bounds = new PixelRect(-100, 0, 2000, 1000);
        var slow = new SlowPointer();
        Assert.Null(slow.Move((100, 100), slow: false, bounds));
        Assert.False(slow.Active);

        // O primeiro movimento com o Ctrl só marca o ponto de partida.
        Assert.Null(slow.Move((100, 100), slow: true, bounds));
        Assert.True(slow.Active);
        Assert.Equal((101, 100), slow.Move((104, 100), slow: true, bounds));
        // O SetCursorPos gera um movimento para onde o cursor foi posto: não conta.
        Assert.Null(slow.Move((101, 100), slow: true, bounds));
        Assert.Equal((102, 98), slow.Move((105, 92), slow: true, bounds));

        // Movimentos de 1 px somam: quatro deles andam 1 px.
        var at = (X: 102, Y: 98);
        for (var i = 0; i < 4; i++)
            at = slow.Move((at.X + 1, at.Y), slow: true, bounds) ?? (at.X + 1, at.Y);
        Assert.Equal((103, 98), at);

        // Não sai da tela virtual.
        slow.Reset((-99, 5));
        Assert.Equal((-100, 5), slow.Move((-139, 5), slow: true, bounds));
        Assert.Equal((-100, 5), slow.Move((-140, 5), slow: true, bounds) ?? (-100, 5));

        // Soltar o Ctrl esquece tudo: a próxima vez começa de onde o mouse estiver.
        Assert.Null(slow.Move((500, 500), slow: false, bounds));
        Assert.False(slow.Active);
        slow.Reset((10, 10)); // sem estar devagar, não liga
        Assert.False(slow.Active);
        Assert.Null(slow.Move((700, 700), slow: true, bounds));
        Assert.Equal((701, 700), slow.Move((704, 700), slow: true, bounds));
    }

    [Fact]
    public void TheZKeyShowsTenTimesBiggerPixelsAndLTurnsTheLoupeOff()
    {
        Sta.Run(() =>
        {
            // Colunas alternadas: pretas nas pares, brancas nas ímpares.
            const int width = 400, height = 300;
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)(x % 2 == 0 ? 0 : 255);
                    pixels[i + 3] = 255;
                }
            }
            var bounds = new PixelRect(0, 0, width, height);
            var monitor = new MonitorInfo(bounds, bounds, true, 1.0);
            var snapshot = ScreenSnapshot.FromPixels(bounds, pixels, [monitor]);
            var hidden = SelectionSession.LoupeHidden;
            var session = SelectionSession.CreateDetached(snapshot, SelectionMode.Area);
            Assert.True(session.LoupeVisible);
            Assert.True(session.HandleKey(Key.L));
            Assert.False(session.LoupeVisible);
            Assert.Equal(hidden, SelectionSession.LoupeHidden); // sem janelas, não grava no state.json

            var surface = new OverlaySurface(session, monitor, (200, 150));
            surface.PreviewZoom((200, 150), (200, 150));
            Assert.True(surface.Zoomed);
            surface.Measure(new Size(width, height));
            surface.Arrange(new Rect(0, 0, width, height));
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(surface);
            var output = new byte[width * height * 4];
            new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0).CopyPixels(output, width * 4, 0);
            int Gray(int x, int y) => output[(y * width + x) * 4 + 1];

            // A célula do pixel 200 (preto) vai de 195 a 204 na tela; a do 201 (branco), de 205 a 214.
            var s = VisualTreeHelper.GetDpi(surface).DpiScaleX;
            int At(int x) => Gray((int)Math.Round(x / s), (int)Math.Round(185 / s));
            Assert.True(At(197) + 60 < At(210), $"célula preta {At(197)}, branca {At(210)}");
            Assert.True(At(187) > At(197) + 60, $"a célula do 199 (branca) {At(187)}");
            SavePng(target, "selecao-zoom.png");
        });
    }

    // Nome do arquivo

    [Fact]
    public void FileNameTemplateFillsTheWordsAndCleansTheName()
    {
        var when = new DateTime(2026, 11, 19, 14, 30, 5);
        Assert.Equal("Captura 2026-11-19 14.30.05", FileNameTemplate.Format(null, when));
        Assert.Equal("Captura 2026-11-19 14.30.05", FileNameTemplate.Format("   ", when));
        Assert.Equal("Google Chrome - 2026-11-19", FileNameTemplate.Format("{programa} - {data}", when, "Google Chrome"));
        // Sem programa, ele some com o separador que sobraria na ponta.
        Assert.Equal("2026-11-19", FileNameTemplate.Format("{programa} - {data}", when));
        Assert.Equal("print 2026 11 19", FileNameTemplate.Format("print {ANO} {Mês} { dia }", when));
        Assert.Equal("a-b-c 14.30.05", FileNameTemplate.Format("a/b:c {hora}", when));
        Assert.Equal("Bloco de notas- 2026", FileNameTemplate.Format("{programa} {ano}", when, "Bloco de notas:"));
        Assert.Equal("tela {x} 19", FileNameTemplate.Format("tela {x} {dia}", when)); // palavra desconhecida fica
        Assert.Equal("con_", FileNameTemplate.Format("con", when));                  // nome reservado do Windows
        // Só o {programa}, sem programa: volta ao padrão.
        Assert.Equal("Captura 2026-11-19 14.30.05", FileNameTemplate.Format("{programa}", when));
        Assert.True(FileNameTemplate.Format(new string('x', 400), when).Length <= 150);
        Assert.Equal("Google Chrome 2026-11-19", FileNameTemplate.Preview("{programa} {data}", when));
    }

    [Fact]
    public void FileNameSettingSurvivesAndAnEmptyOneGoesBackToTheDefault()
    {
        var settings = AppSettings.Parse("""{ "fileName": "{programa} {data}" }""", out _);
        Assert.Equal("{programa} {data}", settings.FileName);
        var empty = AppSettings.Parse("""{ "fileName": null }""", out var rewrite);
        Assert.Equal(FileNameTemplate.Default, empty.FileName);
        Assert.True(rewrite);
        Assert.Contains("\"fileName\": \"Captura {data} {hora}\"", new AppSettings().ToJson());
    }

    [Fact]
    public void SettingsWindowShowsHowTheNameWillLook()
    {
        Sta.Run(() =>
        {
            AppSettings? applied = null;
            var host = new SettingsHost(s =>
            {
                applied = s;
                return [];
            }, () => { }, true, _ => { }, _ => { });
            var window = SettingsWindow.CreateForTest(new AppSettings(), host);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            EditorWindowTests.Pump();
            try
            {
                Assert.Contains("Fica assim: Captura ", window.FileNamePreview);
                window.TypeFileName("{programa} {data}");
                Assert.Equal("{programa} {data}", applied?.FileName);
                Assert.Contains("Fica assim: Google Chrome ", window.FileNamePreview);
                window.TypeFileName("  ");
                Assert.Equal(FileNameTemplate.Default, applied?.FileName);
            }
            finally
            {
                window.Close();
            }
        });
    }

    // Editor: área de uma cor

    [Fact]
    public void SolidAreaFindsTheButtonAroundTheClick()
    {
        Sta.Run(() =>
        {
            // Fundo branco, um "botão" cinza com texto preto dentro (sem encostar nas bordas dele) e um degradê
            // embaixo, do preto ao cinza (longe do branco).
            var pixels = Paint(300, 200, (x, y) =>
                x >= 40 && x < 120 && y >= 30 && y < 70
                    ? (x is >= 60 and < 64 && y is >= 42 and < 58 || y == 50 && x is >= 70 and < 100 ? Colors.Black : Color.FromRgb(200, 200, 205))
                : y >= 150 ? Color.FromRgb((byte)(x * 200 / 299), (byte)(x * 200 / 299), (byte)(x * 200 / 299))
                : Colors.White);
            Assert.Equal(new PixelRect(40, 30, 80, 40), SolidArea.Find(pixels, 50, 40, pixels.Full));
            // O fundo branco: em volta de tudo, até o degradê.
            Assert.Equal(new PixelRect(0, 0, 300, 150), SolidArea.Find(pixels, 5, 5, pixels.Full));
            // No degradê, não vaza para a faixa inteira.
            var gradient = SolidArea.Find(pixels, 150, 170, pixels.Full)!.Value;
            Assert.InRange(gradient.Width, 10, 40); // só os tons perto do clicado (25 px), não os 300
            Assert.Equal(new PixelRect(0, 150, 300, 50).Intersect(gradient), gradient);
            // Fica dentro do recorte; fora dele, nada.
            Assert.Equal(new PixelRect(40, 30, 40, 40), SolidArea.Find(pixels, 50, 40, new PixelRect(0, 0, 80, 200)));
            Assert.Null(SolidArea.Find(pixels, 250, 40, new PixelRect(0, 0, 80, 200)));
        });
    }

    [Fact]
    public void CtrlClickCoversTheAreaWithTheBoxTools()
    {
        Sta.Run(() =>
        {
            var image = Paint(400, 300, (x, y) => x >= 100 && x < 260 && y >= 80 && y < 160 ? Color.FromRgb(40, 90, 200) : Colors.White).Bitmap;
            var window = Offscreen(EditorWindow.Create(image, null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                var area = new Rect(100, 80, 160, 80);

                // Retângulo de contorno: por fora da área, para ela ficar inteira à mostra.
                window.HandleKeyPress(Key.R, ModifierKeys.None);
                Assert.False(canvas.PointerDown(new Point(150, 100), solid: true));
                var half = EditorPalette.Stroke[canvas.SizeLevel] / 2;
                var rectangle = Assert.IsType<RectangleAnnotation>(Assert.Single(document.Annotations));
                Assert.Equal(new Rect(area.X - half, area.Y - half, area.Width + 2 * half, area.Height + 2 * half), rectangle.Rect);
                Assert.Equal(0, canvas.Selected);

                // Marca-texto: em cima da área, do tamanho dela.
                window.HandleKeyPress(Key.H, ModifierKeys.None);
                canvas.PointerDown(new Point(200, 150), solid: true);
                Assert.Equal(area, Assert.IsType<HighlightAnnotation>(document.Annotations[^1]).Rect);

                // Seleção: marca o trecho (Ctrl+C copiaria só ele).
                window.HandleKeyPress(Key.V, ModifierKeys.None);
                canvas.PointerDown(new Point(120, 90), solid: true);
                Assert.Equal(area, canvas.Area);

                // Recorte: corta nela.
                window.HandleKeyPress(Key.C, ModifierKeys.None);
                canvas.PointerDown(new Point(120, 90), solid: true);
                Assert.Equal(new PixelRect(100, 80, 160, 80), document.Crop);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    // Editor: fora da imagem

    [Fact]
    public void AnnotationsOutsideTheImageGrowTheCanvas()
    {
        Sta.Run(() =>
        {
            var gray = Color.FromRgb(240, 240, 240);
            var pixels = Paint(200, 100, (x, y) => x is >= 20 and < 180 && y is >= 20 and < 80 ? Color.FromRgb(30, 30, 30) : gray);
            var document = new EditorDocument(pixels, null, null);
            Assert.Equal(gray, document.CanvasColor);

            // Passando pouco da borda (o traço de um retângulo em volta do que encosta nela), continua cortada.
            document.Add(new RectangleAnnotation(new Rect(185, 10, 20, 20), Red, 5));
            Assert.Equal(pixels.Full, document.Extent);
            // Marca-texto, esconder e borracha não aumentam a tela.
            document.Add(new HighlightAnnotation(new Rect(150, 40, 300, 20), Red));
            document.Add(new PixelateAnnotation(new Rect(-80, 0, 120, 50), 8));
            Assert.Equal(pixels.Full, document.Extent);

            // Uma seta para a direita: a tela vai até ela, com folga.
            var arrow = new ArrowAnnotation(new Point(150, 50), new Point(320, 50), Red, 5);
            document.Add(arrow);
            var right = (int)Math.Ceiling(arrow.Bounds.Right) + EditorDocument.GrowthPadding;
            Assert.Equal(PixelRect.FromEdges(0, 0, right, 100), document.Extent);
            Assert.Equal((right, 100), document.OutputSize);
            var output = EditorRenderer.Render(document);
            Assert.Equal(right, output.PixelWidth);
            Assert.Equal(gray, PixelOf(output, right - 4, 5));               // a parte nova, da cor da borda
            Assert.Equal(Color.FromRgb(30, 30, 30), PixelOf(output, 100, 70)); // a imagem no lugar
            Assert.Equal(Red, PixelOf(output, 280, 50));                    // a seta fora da imagem
            Assert.Equal(gray, PixelOf(output, 210, 42));                   // o marca-texto fica só na imagem

            // Para a esquerda e para cima: a imagem anda junto.
            document.Add(new TextAnnotation(new Point(-150, -60), "Fora", Colors.Black, 24, TextLook.Plain, "Segoe UI", Bold: false));
            var extent = document.Extent;
            Assert.True(extent.X < -100 && extent.Y < -40, $"tela {extent}");
            output = EditorRenderer.Render(document);
            Assert.Equal((extent.Width, extent.Height), (output.PixelWidth, output.PixelHeight));
            Assert.Equal(Color.FromRgb(30, 30, 30), PixelOf(output, 100 - extent.X, 70 - extent.Y));

            // Voltar a anotação para dentro (ou apagar) diminui a tela de novo; desfazer volta.
            document.Remove(document.Annotations.Count - 1);
            Assert.Equal(PixelRect.FromEdges(0, 0, right, 100), document.Extent);
            document.Undo();
            Assert.Equal(extent, document.Extent);

            // Recortar volta a tela ao recorte: as que já existiam ficam cortadas por ele.
            document.SetCrop(new PixelRect(0, 0, 100, 100));
            Assert.Equal(new PixelRect(0, 0, 100, 100), document.Extent);
            Assert.All(document.Annotations, a => Assert.True(a.Clipped));
            // Mover uma cortada não a faz crescer; uma nova cresce.
            document.Replace(document.Annotations.Count - 2, arrow.Offset(new Vector(0, 10)));
            Assert.True(document.Annotations[^2].Clipped);
            Assert.Equal(new PixelRect(0, 0, 100, 100), document.Extent);
            var counter = new CounterAnnotation(new Point(140, 50), 1, Red, 15);
            document.Add(counter);
            Assert.False(document.Annotations[^1].Clipped);
            Assert.Equal(PixelRect.FromEdges(0, 0, (int)Math.Ceiling(counter.Bounds.Right) + EditorDocument.GrowthPadding, 100), document.Extent);
            document.Undo();
            document.Undo();
            document.Undo();
            Assert.Equal(extent, document.Extent);

            // Até 6000 px para cada lado.
            document.Add(new LineAnnotation(new Point(100, 50), new Point(50_000, 50), Red, 3));
            Assert.Equal(pixels.Width + EditorDocument.MaxGrowth, document.Extent.Right);

            // Com moldura, ela vai em volta da tela inteira.
            document.SetFrame(new FrameStyle());
            var (x, y) = document.FrameInset;
            Assert.Equal((document.Extent.Width + 2 * x, document.Extent.Height + 2 * y), document.OutputSize);
        });
    }

    [Fact]
    public void TransparentImagesGrowWithATransparentCanvas()
    {
        Sta.Run(() =>
        {
            var pixels = Paint(100, 100, (x, y) => x < 50 ? Colors.Transparent : Colors.Orange, alpha: true);
            var document = new EditorDocument(pixels, null, null);
            Assert.Equal(Colors.Transparent, document.CanvasColor);
            document.Add(new ArrowAnnotation(new Point(50, 50), new Point(200, 50), Red, 5));
            var output = EditorRenderer.Render(document);
            Assert.Equal(PixelFormats.Bgra32, output.Format);
            var bgra = new byte[output.PixelWidth * output.PixelHeight * 4];
            output.CopyPixels(bgra, output.PixelWidth * 4, 0);
            Assert.Equal(0, bgra[(5 * output.PixelWidth + output.PixelWidth - 3) * 4 + 3]);
        });
    }

    [Fact]
    public void DrawingStartsOnTheDarkBackgroundAroundTheImage()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                var canvas = window.Surface;
                var document = window.Document;
                Assert.True(canvas.DrawsOutside); // a seta, ferramenta inicial das capturas

                // Uma seta que começa à esquerda da imagem e entra nela.
                EditorPolishTests.Drag(canvas, -160, 300, 120, 300);
                var arrow = Assert.IsType<ArrowAnnotation>(Assert.Single(document.Annotations));
                Assert.Equal(new Point(-160, 300), arrow.From);
                Assert.True(document.Extent.X < -160, $"tela {document.Extent}");
                // O canvas segue a tela: o mesmo ponto da imagem volta igual.
                var p = canvas.FromImage(new Point(-150, 310));
                Assert.True(p.X > 0, $"o começo da seta fica dentro do canvas ({p})");
                Assert.True((canvas.ToImage(p) - new Point(-150, 310)).Length < 1e-6);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "editor-fora-da-imagem.png");

                // A seleção, o recorte e o esconder não começam fora.
                window.HandleKeyPress(Key.V, ModifierKeys.None);
                Assert.False(canvas.DrawsOutside);
                window.HandleKeyPress(Key.P, ModifierKeys.None);
                Assert.False(canvas.DrawsOutside);

                // Ctrl+Shift+E achata: a tela inteira vira a imagem, sem anotações; Ctrl+Z volta.
                var extent = document.Extent;
                Assert.True(window.HandleKeyPress(Key.E, ModifierKeys.Control | ModifierKeys.Shift));
                Assert.Empty(document.Annotations);
                Assert.Equal((extent.Width, extent.Height), (document.Pixels.Width, document.Pixels.Height));
                Assert.Equal(document.Pixels.Full, document.Extent);
                Assert.Equal(document.Pixels.Full, document.Crop);
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Assert.Single(document.Annotations);
                Assert.Equal(extent, document.Extent);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void FlattenBakesTheAnnotationsIntoTheImage()
    {
        Sta.Run(() =>
        {
            var pixels = Paint(200, 100, (_, _) => Colors.White);
            var document = new EditorDocument(pixels, null, null);
            Assert.False(document.CanFlatten);
            Assert.False(document.Flatten());
            document.Add(new RectangleAnnotation(new Rect(20, 20, 60, 40), Red, 5, ShapeFill.Solid));
            document.SetFrame(new FrameStyle());
            var before = EditorRenderer.Render(document);
            Assert.True(document.Flatten());
            Assert.Empty(document.Annotations);
            Assert.NotNull(document.Frame); // a moldura fica
            Assert.Equal(Red, PixelOf(document.Pixels.Bitmap, 50, 40));
            Assert.Equal(Colors.White, PixelOf(document.Pixels.Bitmap, 150, 40));
            var after = EditorRenderer.Render(document);
            Assert.Equal((before.PixelWidth, before.PixelHeight), (after.PixelWidth, after.PixelHeight));
            Assert.Null(document.Turn);
            document.Undo();
            Assert.Single(document.Annotations);
            Assert.Same(pixels, document.Pixels);
        });
    }

    [Fact]
    public void ClippedAnnotationsComeBackClipped()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("edicoes-cortadas");
            var file = Path.Combine(folder, "cortada.png");
            File.WriteAllBytes(file, CaptureOutput.EncodePng(EditorWindowTests.SampleImage()));
            var data = Path.Combine(Path.GetDirectoryName(folder)!, Path.GetFileName(folder) + "-dados");
            if (Directory.Exists(data))
                Directory.Delete(data, recursive: true);
            Directory.CreateDirectory(data);
            var previous = (EditSessions.Folder, EditorWindow.SaveFolder);
            EditSessions.Folder = data;
            EditorWindow.SaveFolder = folder;
            try
            {
                var pixels = ImagePixels.From(EditorWindowTests.SampleImage());
                Annotation[] annotations =
                [
                    new ArrowAnnotation(new Point(10, 10), new Point(-300, 10), Red, 5) { Clipped = true },
                    new ArrowAnnotation(new Point(10, 10), new Point(-300, 10), Red, 5),
                ];
                EditSessions.Remember(file, new EditSnapshot(pixels, annotations, pixels.Full, null), fileMatches: false);
                Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
                var back = EditSessions.Find(file)!.Value.Snapshot;
                Assert.True(back.Annotations[0].Clipped);
                Assert.False(back.Annotations[1].Clipped);

                // Uma edição guardada antes (versão 1): todas eram cortadas pelo recorte, e continuam.
                var index = Directory.GetFiles(data, "edicao.json", SearchOption.AllDirectories).Single();
                var json = JsonNode.Parse(File.ReadAllText(index))!.AsObject();
                json["version"] = 1;
                foreach (var node in json["annotations"]!.AsArray())
                    node!.AsObject().Remove("clipped");
                File.WriteAllText(index, json.ToJsonString());
                back = EditSessions.Find(file)!.Value.Snapshot;
                Assert.All(back.Annotations, a => Assert.True(a.Clipped));

                var document = new EditorDocument(pixels, file, null);
                document.Restore(back);
                Assert.Equal(pixels.Full, document.Extent);
            }
            finally
            {
                EditSessions.Flush(TimeSpan.FromSeconds(20));
                (EditSessions.Folder, EditorWindow.SaveFolder) = previous;
            }
        });
    }

    /// <summary>Uma imagem pintada pixel a pixel.</summary>
    private static ImagePixels Paint(int width, int height, Func<int, int, Color> color, bool alpha = false)
    {
        var bgra = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var c = color(x, y);
                var i = (y * width + x) * 4;
                bgra[i] = c.B;
                bgra[i + 1] = c.G;
                bgra[i + 2] = c.R;
                bgra[i + 3] = alpha ? c.A : (byte)255;
            }
        }
        return ImagePixels.FromBgra(bgra, width, height, alpha);
    }

    private static Color PixelOf(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static void SavePng(BitmapSource image, string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Captura-testes");
        Directory.CreateDirectory(folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(folder, name));
        encoder.Save(stream);
    }
}
