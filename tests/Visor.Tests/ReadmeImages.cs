using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Visor.Batch;
using Visor.Board;
using Visor.Capture;
using Visor.Editor;
using Visor.Output;
using Visor.Recording;
using Visor.Selection;
using Visor.Settings;
using Visor.Tray;
using Visor.Ui;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>
/// As imagens do README (docs\imagens): as janelas de verdade, desenhadas fora da tela e postas numa
/// moldura de janela do Windows 11, e duas animações feitas com os mesmos gestos que o mouse faz.
/// Nada aparece na tela nem mexe no mouse. Só roda quando pedido, porque grava no repositório:
/// <c>$env:VISOR_README_IMAGES = "1"; dotnet test Visor.slnx --filter ReadmeImages</c>
/// </summary>
[Collection(WindowTests.Name)]
public class ReadmeImages
{
    private static readonly Typeface Regular = new("Segoe UI");
    private static readonly Typeface Semibold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Color EditorCaption = Color.FromRgb(0x25, 0x25, 0x26);
    private static readonly Color DialogCaption = Color.FromRgb(0x20, 0x20, 0x20);

    private static string Output = "";

    // Os arquivos de exemplo ficam na pasta temporária, que tem o nome do usuário do Windows no caminho.
    // Nas imagens, as janelas mostram uma pasta de exemplo no lugar (HideUserFolder, chamado pelo Render).
    private static readonly string DemoFolder = Path.Combine(Path.GetTempPath(), "Visor-demo");
    private static readonly string UserFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private const string ShownUserFolder = @"C:\Users\hiq";
    private const string ShownDemoFolder = ShownUserFolder + @"\Pictures";

    [Fact]
    public void GeneratesTheReadmeImages()
    {
        if (Environment.GetEnvironmentVariable("VISOR_README_IMAGES") is not { Length: > 0 })
            return;
        Output = Path.Combine(RepositoryRoot(), "docs", "imagens");
        Directory.CreateDirectory(Output);
        Sta.Run(() =>
        {
            EditorAndAnimation();
            AreaAndOcr();
            FramedOutput();
            SelectionOverlay();
            Recent();
            Whiteboard();
            SettingsPage();
            TrayMenu();
            Viewer();
            BatchPage();
            TypeIcons();
        });
    }

    // Os ícones de cada tipo de imagem (Assets\Tipos), lado a lado e com fundo transparente

    private static void TypeIcons()
    {
        var folder = Path.Combine(RepositoryRoot(), "src", "Visor", "Assets", "Tipos");
        var types = Infrastructure.FileAssociations.Types;
        const int size = 96, gap = 14;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            for (var i = 0; i < types.Length; i++)
            {
                using var stream = File.OpenRead(Path.Combine(folder, $"{types[i].Id}.ico"));
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                dc.DrawImage(decoder.Frames.MaxBy(f => f.PixelWidth)!, new Rect(i * (size + gap), 0, size, size));
            }
        }
        var target = new RenderTargetBitmap(types.Length * (size + gap) - gap, size, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        SavePng(target, "icones.png");
    }

    // Editor: anota um print (seta que entorta, retângulo, etiqueta, contador, desfoque só do texto)

    private static void EditorAndAnimation()
    {
        var window = Prepare(EditorWindow.Create(Page(), null), 1360, 940);
        try
        {
            var canvas = window.Surface;
            var frames = new List<(BitmapSource, int)>();
            void Frame(Point at, int delay = 45) => frames.Add((Shot(window, at, scale: 0.5), delay));
            void Drag(Point from, Point to, int steps)
            {
                canvas.PointerDown(from);
                Frame(from);
                for (var i = 1; i <= steps; i++)
                {
                    var p = from + (to - from) * i / steps;
                    canvas.PointerMove(p, shift: false);
                    EditorWindowTests.Pump();
                    Frame(p);
                }
                canvas.PointerUp();
                EditorWindowTests.Pump();
            }

            Frame(new Point(560, 720), 900);
            Drag(new Point(470, 690), new Point(420, 544), 7);                 // seta até a linha da hospedagem
            var arrow = (ArrowAnnotation)window.Document.Annotations[0];
            Drag(arrow.Middle, arrow.Middle + new Vector(42, 4), 5);           // entorta pelo meio
            Frame(arrow.Middle + new Vector(42, 4), 500);

            window.HandleKeyPress(Key.R, ModifierKeys.None);
            Drag(new Point(74, 492), new Point(650, 536), 6);                  // a linha da tabela
            Frame(new Point(650, 536), 400);

            window.HandleKeyPress(Key.T, ModifierKeys.None);
            window.SetTextStyle(look: TextLook.Box);
            var label = new Point(340, 700);
            canvas.PointerDown(label);
            EditorWindowTests.Pump();
            var words = "O maior gasto";
            for (var i = 1; i <= words.Length; i += 3)
            {
                window.ActiveTextBox!.Text = words[..Math.Min(words.Length, i)];
                EditorWindowTests.Pump();
                Frame(label + new Vector(4, 4), 60);
            }
            window.ActiveTextBox!.Text = words;
            window.CommitText();
            EditorWindowTests.Pump();
            Frame(label + new Vector(4, 4), 500);

            window.HandleKeyPress(Key.N, ModifierKeys.None);
            foreach (var spot in new[] { new Point(54, 199), new Point(54, 514), new Point(1226, 326) })
            {
                canvas.PointerDown(spot);
                EditorWindowTests.Pump();
                Frame(spot, 350);
            }

            // Esconder: desfoque só das letras do nome e do código da reserva (o cartão continua nítido).
            window.HandleKeyPress(Key.P, ModifierKeys.None);
            window.SetHideMode(blur: true);
            window.SetTextOnly(true);
            Drag(new Point(780, 240), new Point(1150, 302), 7);               // até a perna do "g" de "Código"
            window.HandleKeyPress(Key.Escape, ModifierKeys.None);
            EditorWindowTests.Pump();
            Frame(new Point(1150, 302), 2200);

            SaveGif(frames, "anotar.gif");
            SavePng(Framed(Render(window), "Visor — editor", EditorCaption), "editor.png");
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    }

    // Trecho marcado e OCR dele

    private static void AreaAndOcr()
    {
        var copied = new List<string>();
        var originalText = EditorWindow.SetClipboardText;
        EditorWindow.SetClipboardText = copied.Add;
        var window = Prepare(EditorWindow.Create(Page(), null), 1360, 940);
        try
        {
            var canvas = window.Surface;
            var frames = new List<(BitmapSource, int)>();
            void Frame(Point at, int delay = 45) => frames.Add((Shot(window, at, scale: 0.5), delay));

            window.HandleKeyPress(Key.V, ModifierKeys.None);
            Frame(new Point(78, 186), 700);
            var from = new Point(76, 186);
            var to = new Point(724, 262);
            canvas.PointerDown(from);
            for (var i = 1; i <= 8; i++)
            {
                var p = from + (to - from) * i / 8;
                canvas.PointerMove(p, shift: false);
                EditorWindowTests.Pump();
                Frame(p);
            }
            canvas.PointerUp();
            EditorWindowTests.Pump();
            Frame(to, 1400);

            window.HandleKeyPress(Key.C, ModifierKeys.Control | ModifierKeys.Shift);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (window.RecognizedText is null && clock.ElapsedMilliseconds < 10000)
            {
                EditorWindowTests.Pump();
                Thread.Sleep(20);
            }
            EditorWindowTests.Pump();
            Frame(to, 2600);
            SaveGif(frames, "trecho.gif");
        }
        finally
        {
            EditorWindow.SetClipboardText = originalText;
            window.CloseWithoutSaving();
        }
    }

    // A imagem final com moldura (o que vai para o grupo da viagem)

    private static void FramedOutput()
    {
        var window = Prepare(EditorWindow.Create(Page(), null), 1360, 940);
        try
        {
            var document = window.Document;
            document.Add(new RectangleAnnotation(new Rect(74, 492, 576, 44), EditorPalette.Swatches[0], 5));
            document.Add(new ArrowAnnotation(new Point(470, 640), new Point(420, 544), EditorPalette.Swatches[0], 5, new Point(500, 580)));
            document.Add(new TextAnnotation(new Point(340, 640), "O maior gasto", EditorPalette.Swatches[0], 22, TextLook.Box));
            document.SetCrop(new PixelRect(60, 290, 610, 400));
            document.SetFrame(new FrameStyle(Background: 0, Margin: 1, Corners: 2, Shadow: 2));
            SavePng(EditorRenderer.Render(document), "moldura.png");
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    }

    // A seleção de área sobre a tela congelada, com a lupa e o tamanho

    private static void SelectionOverlay()
    {
        var page = Page();
        var pixels = new byte[page.PixelWidth * page.PixelHeight * 4];
        new FormatConvertedBitmap(page, PixelFormats.Bgr32, null, 0).CopyPixels(pixels, page.PixelWidth * 4, 0);
        var bounds = new PixelRect(0, 0, page.PixelWidth, page.PixelHeight);
        var monitor = new MonitorInfo(bounds, bounds, true, 1.0);
        var snapshot = ScreenSnapshot.FromPixels(bounds, pixels, [monitor]);
        // O canto da seleção sobre o canto da tabela: a lupa mostra as linhas dela, pixel a pixel.
        var corner = (X: 642, Y: 613);
        var surface = new OverlaySurface(SelectionSession.CreateDetached(snapshot, Selection.SelectionMode.Area), monitor, corner);
        surface.Measure(new Size(bounds.Width, bounds.Height));
        surface.Arrange(new Rect(0, 0, bounds.Width, bounds.Height));
        surface.PreviewDrag((74, 292), corner);
        surface.UpdateLayout();
        var target = new RenderTargetBitmap(bounds.Width, bounds.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(surface);
        SavePng(Framed(WithCursor(target, new Point(corner.X, corner.Y)), null, DialogCaption), "selecao.png");
    }

    // Capturas recentes (clique esquerdo na bandeja)

    private static void Recent()
    {
        var folder = Path.Combine(DemoFolder, "Capturas");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var today = DateTime.Today;
        (string Name, DateTime When, BitmapSource Image)[] captures =
        [
            ("Captura 1.png", today.AddHours(14.55), Page()),
            ("Captura 2.png", today.AddHours(13.1), Slide()),
            ("Captura 3.png", today.AddHours(11.8), Chart()),
            ("Captura 4.png", today.AddHours(9.35), Crop(Page(), new Int32Rect(60, 290, 610, 336))),
            ("Captura 5.png", today.AddDays(-1).AddHours(18.7), Schedule()),
            ("Captura 6.png", today.AddDays(-1).AddHours(16.05), Photo(1600, 1067)),
        ];
        foreach (var (name, when, image) in captures)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, CaptureOutput.EncodePng(image));
            File.SetLastWriteTime(path, when);
        }
        // Uma gravação em GIF, para a lista mostrar o selo com a duração.
        var gif = Path.Combine(folder, "Captura 7.gif");
        WriteGif(gif, [Chart(), Highlighted(Chart(), new Rect(700, 180, 380, 470))], TimeSpan.FromSeconds(1.6));
        File.SetLastWriteTime(gif, today.AddHours(10.4));
        // A lateral mostra os atalhos padrão, como numa instalação nova.
        var defaults = new AppSettings();
        var originalShortcut = RecentWindow.Shortcut;
        RecentWindow.Shortcut = action => MenuCommands.Shortcut(defaults, action);
        var window = RecentWindow.CreateForTest(folder);
        Offscreen(window, 1104, 680);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!window.ThumbnailsReady && clock.ElapsedMilliseconds < 8000)
            {
                EditorWindowTests.Pump();
                Thread.Sleep(20);
            }
            EditorWindowTests.Pump();
            SavePng(Framed(Render(window), window.Title, DialogCaption), "recentes.png");
        }
        finally
        {
            window.Close();
            RecentWindow.Shortcut = originalShortcut;
        }
    }

    /// <summary>Um GIF de verdade, pelo mesmo codificador das gravações: os quadros em tempos iguais.</summary>
    private static void WriteGif(string path, BitmapSource[] frames, TimeSpan length)
    {
        var width = frames[0].PixelWidth;
        var height = frames[0].PixelHeight;
        using var writer = new GifWriter(File.Create(path), width, height);
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < frames.Length; i++)
        {
            new FormatConvertedBitmap(frames[i], PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
            writer.Add(pixels, length * i / frames.Length);
        }
        writer.Finish(length);
    }

    /// <summary>A imagem com um retângulo vermelho por cima, como uma anotação.</summary>
    private static BitmapSource Highlighted(BitmapSource image, Rect area) => Draw(image.PixelWidth, image.PixelHeight, dc =>
    {
        dc.DrawImage(image, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(EditorPalette.Swatches[0]), 8), area, 6, 6);
    });

    // Quadro branco: capturas, nota, seta, texto e caneta em volta do plano da viagem

    private static void Whiteboard()
    {
        var folder = Path.Combine(DemoFolder, "Quadros");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var previousFolder = BoardWindow.Folder;
        BoardWindow.Folder = folder;
        var window = new BoardWindow(Path.Combine(folder, "Viagem a Lisboa.quadro"));
        Offscreen(window, 1280, 760);
        try
        {
            var red = EditorPalette.Swatches[0];
            var green = EditorPalette.Swatches[2];
            var blue = EditorPalette.Swatches[3];
            var ink = EditorPalette.Swatches[4];
            var slide = Frozen(new TransformedBitmap(Slide(), new ScaleTransform(0.4, 0.4)));
            var chart = Frozen(new TransformedBitmap(Chart(), new ScaleTransform(0.38, 0.38)));
            var schedule = Frozen(new TransformedBitmap(Schedule(), new ScaleTransform(0.36, 0.36)));
            window.Document.Add(
                new TextAnnotation(new Point(40, 0), "Viagem a Lisboa", ink, 44, TextLook.Plain),
                new ImageAnnotation(new Rect(40, 90, slide.PixelWidth, slide.PixelHeight), slide),
                new ImageAnnotation(new Rect(620, 90, chart.PixelWidth, chart.PixelHeight), chart),
                new ImageAnnotation(new Rect(40, 440, schedule.PixelWidth, schedule.PixelHeight), schedule),
                new RectangleAnnotation(new Rect(880, 150, 180, 200), red, 5),
                new ArrowAnnotation(new Point(1150, 420), new Point(1010, 360), red, 5, new Point(1120, 360)),
                new TextAnnotation(new Point(1060, 430), "Mais barato\nem março", red, 28, TextLook.Plain),
                new NoteAnnotation(new Rect(600, 450, 220, 200), "Reservar o hotel até sexta", BoardCanvas.DefaultNote),
                new NoteAnnotation(new Rect(850, 520, 220, 200), "Ver o seguro viagem", Color.FromRgb(0x9C, 0xD6, 0xA0)),
                new FreehandAnnotation(Wave(new Point(40, 395), 480), blue, 4),
                new EllipseAnnotation(new Rect(1100, 560, 120, 120), green, 4, ShapeFill.Translucent));
            window.Board.ClearSelection();
            window.FitToContent();
            EditorWindowTests.Pump();
            SavePng(Framed(Render(window), "Viagem a Lisboa – Quadro – Visor", DialogCaption), "quadro.png");
        }
        finally
        {
            window.Close();
            BoardWindow.Folder = previousFolder;
        }
    }

    /// <summary>Um traço de caneta que sobe e desce, como um sublinhado feito à mão.</summary>
    private static Point[] Wave(Point start, double length) =>
        [.. Enumerable.Range(0, 49).Select(i => new Point(start.X + length * i / 48, start.Y + Math.Sin(i / 48.0 * Math.PI * 5) * 6))];

    private static BitmapSource Frozen(BitmapSource image)
    {
        image.Freeze();
        return image;
    }

    private static void SettingsPage()
    {
        var host = new SettingsHost(_ => [], () => { }, true, _ => { }, _ => { });
        var settings = new AppSettings { SaveFolder = Path.Combine(DemoFolder, "Capturas") };
        var window = SettingsWindow.CreateForTest(settings, host);
        Offscreen(window, 720, 990);
        try
        {
            EditorWindowTests.Pump();
            SavePng(Framed(Render(window), window.Title, DialogCaption), "configuracoes.png");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TrayMenu()
    {
        var (menu, items) = TrayIcon.BuildMenu(_ => { });
        TrayIcon.UpdateShortcuts(items, new AppSettings());
        menu.Size = menu.GetPreferredSize(System.Drawing.Size.Empty);
        using var bitmap = new System.Drawing.Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, menu.Width, menu.Height));
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        SavePng(Framed(image, null, DialogCaption, corner: 8, margin: 40), "bandeja.png");
        menu.Dispose();
    }

    // Visualizador: uma foto com o painel de informações

    private static void Viewer()
    {
        static ulong Rational(uint numerator, uint denominator) => numerator | ((ulong)denominator << 32);
        var folder = Path.Combine(DemoFolder, "Fotos");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=271}", "Apple");
        metadata.SetQuery("/app1/ifd/{ushort=272}", "iPhone 13");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
        metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:10:12 17:42:00");
        metadata.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)64);
        metadata.SetQuery("/app1/ifd/exif/{ushort=33437}", Rational(16, 10));
        metadata.SetQuery("/app1/ifd/exif/{ushort=33434}", Rational(1, 500));
        metadata.SetQuery("/app1/ifd/exif/{ushort=37386}", Rational(51, 10));
        metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "S");
        metadata.SetQuery("/app1/ifd/gps/{ushort=2}", new[] { Rational(22, 1), Rational(57, 1), Rational(1200, 100) });
        metadata.SetQuery("/app1/ifd/gps/{ushort=3}", "W");
        metadata.SetQuery("/app1/ifd/gps/{ushort=4}", new[] { Rational(43, 1), Rational(12, 1), Rational(3000, 100) });
        var file = Path.Combine(folder, "IMG_2041.jpg");
        File.WriteAllBytes(file, EncodeJpeg(Photo(2400, 1600), metadata));
        File.SetLastWriteTime(file, new DateTime(2026, 10, 12, 18, 5, 0)); // "Modificado em" fixo: a imagem não muda a cada geração
        File.WriteAllBytes(Path.Combine(folder, "IMG_2042.jpg"), EncodeJpeg(Photo(2400, 1600, evening: true), new BitmapMetadata("jpg")));

        var window = Prepare(EditorWindow.Create(ImageFiles.Load(file)), 1360, 900);
        try
        {
            window.HandleKeyPress(Key.V, ModifierKeys.None);
            window.ToggleInfo();
            EditorWindowTests.Pump();
            EditorWindowTests.Pump();
            SavePng(Framed(Render(window), window.Title, EditorCaption), "visualizador.png");
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    }

    private static void BatchPage()
    {
        var folder = Path.Combine(DemoFolder, "Viagem");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        (string Name, BitmapSource Image)[] files =
        [
            ("Lisboa - pôr do sol.jpg", Photo(1600, 1200, evening: true)),
            ("Roteiro - slide 1.png", Slide()),
            ("Preço da passagem.png", Chart()),
            ("Orçamento da viagem.png", Page()),
        ];
        var paths = new List<string>();
        foreach (var (name, image) in files)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, name.EndsWith(".jpg") ? EncodeJpeg(image, new BitmapMetadata("jpg")) : CaptureOutput.EncodePng(image));
            paths.Add(path);
        }
        var window = BatchWindow.Create(paths);
        Offscreen(window, 920, 640);
        try
        {
            for (var i = 0; i < 40; i++)
            {
                EditorWindowTests.Pump();
                Thread.Sleep(25);
            }
            SavePng(Framed(Render(window), window.Title, DialogCaption), "lote.png");
        }
        finally
        {
            window.Close();
        }
    }

    // Os "prints" de exemplo

    /// <summary>
    /// Uma página aberta no navegador, 1280×800: o roteiro de uma viagem, com parágrafo, a tabela do
    /// orçamento, a reserva do hotel (os dados que o editor desfoca) e um gráfico.
    /// </summary>
    internal static BitmapSource Page() => Draw(1280, 800, dc =>
    {
        dc.DrawRectangle(Fill(0xDE, 0xE1, 0xE6), null, new Rect(0, 0, 1280, 80));
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(10, 8, 300, 34), 8, 8);
        Text(dc, "Lisboa em 5 dias — roteiro", 13, Regular, Fill(0x20, 0x21, 0x24), 26, 16);
        Text(dc, "+", 18, Regular, Fill(0x5F, 0x63, 0x68), 324, 11);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(10, 48, 1260, 26), 13, 13);
        Text(dc, "exemplo.com.br/viagens/lisboa-em-5-dias", 12.5, Regular, Fill(0x5F, 0x63, 0x68), 30, 52);
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 80, 1280, 720));

        Text(dc, "Lisboa em 5 dias: roteiro e orçamento", 30, Bold, Fill(0x11, 0x18, 0x27), 78, 104);
        Text(dc, "Planejamento da viagem · março de 2027", 14, Regular, Fill(0x6B, 0x72, 0x80), 80, 148);
        Paragraph(dc, "Cinco dias em Lisboa, em março: hotel perto da Baixa, um dia inteiro em Sintra e o resto do tempo para andar a pé por Alfama, Chiado e Belém, deixando o bonde 28 para os dias de chuva e as subidas mais puxadas.",
            16, 80, 188, 640, Fill(0x37, 0x41, 0x51));

        // As contas fecham: 18 + 25 + 60 + 95 + 20 = 218 por dia, e cinco diárias no hotel.
        Text(dc, "Orçamento por dia, para duas pessoas", 16, Semibold, Fill(0x11, 0x18, 0x27), 80, 300);
        string[][] rows =
        [
            ["Item", "Por dia", "Em 5 dias"], ["Transporte", "€ 18", "€ 90"], ["Passeios", "€ 25", "€ 125"],
            ["Alimentação", "€ 60", "€ 300"], ["Hospedagem", "€ 95", "€ 475"], ["Compras", "€ 20", "€ 100"], ["Total", "€ 218", "€ 1.090"],
        ];
        double[] columns = [96, 344, 494];
        for (var i = 0; i < rows.Length; i++)
        {
            var top = 334 + i * 40;
            if (i == 0 || i % 2 == 0)
                dc.DrawRectangle(i == 0 ? Fill(0xF1, 0xF5, 0xF9) : Fill(0xFA, 0xFB, 0xFC), null, new Rect(80, top, 562, 40));
            dc.DrawRectangle(Fill(0xE5, 0xE7, 0xEB), null, new Rect(80, top + 39, 562, 1));
            for (var c = 0; c < 3; c++)
                Text(dc, rows[i][c], 15, i == 0 || i == rows.Length - 1 ? Semibold : Regular, Fill(0x1F, 0x29, 0x37), columns[c], top + 10);
        }

        // 10/03/2027 é uma quarta-feira: cinco noites, de quarta a segunda de manhã.
        dc.DrawRoundedRectangle(Fill(0xF8, 0xFA, 0xFC), new Pen(Fill(0xE2, 0xE8, 0xF0), 1), new Rect(760, 188, 440, 210), 12, 12);
        Text(dc, "Reserva do hotel", 16, Semibold, Fill(0x11, 0x18, 0x27), 784, 206);
        Text(dc, "Hóspede: Marina Duarte Alves", 15, Regular, Fill(0x37, 0x41, 0x51), 784, 246);
        Text(dc, "Código da reserva: 4F7K-2291", 15, Regular, Fill(0x37, 0x41, 0x51), 784, 278);
        Text(dc, "Entrada 10/03 · saída 15/03", 15, Regular, Fill(0x37, 0x41, 0x51), 784, 316);
        Text(dc, "Quarto duplo, com café da manhã", 15, Regular, Fill(0x37, 0x41, 0x51), 784, 348);

        // Os cinco dias somam os € 1.090 da tabela; a linha é a média, € 218.
        Text(dc, "Gasto previsto por dia (€)", 14, Semibold, Fill(0x11, 0x18, 0x27), 760, 440);
        int[] values = [212, 246, 198, 231, 203];
        string[] days = ["Qua", "Qui", "Sex", "Sáb", "Dom"];
        for (var i = 0; i < values.Length; i++)
        {
            var height = (values[i] - 150) * 2.3;
            dc.DrawRoundedRectangle(Fill(0x3B, 0x82, 0xF6), null, new Rect(776 + i * 82, 712 - height, 44, height), 5, 5);
            Text(dc, days[i], 13, Regular, Fill(0x6B, 0x72, 0x80), 786 + i * 82, 720);
        }
        var limit = 712 - (218 - 150) * 2.3;
        dc.DrawLine(new Pen(Fill(0xE5, 0x39, 0x35), 1.5) { DashStyle = DashStyles.Dash }, new Point(766, limit), new Point(1190, limit));
        Text(dc, "218", 12, Semibold, Fill(0xE5, 0x39, 0x35), 1194, limit - 9);
    });

    private static BitmapSource Slide() => Draw(1280, 720, dc =>
    {
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x0F, 0x17, 0x2A), Color.FromRgb(0x1E, 0x3A, 0x8A), 30), null, new Rect(0, 0, 1280, 720));
        Text(dc, "Lisboa: o que não perder", 58, Bold, Brushes.White, 90, 90);
        Text(dc, "Roteiro da viagem · março de 2027", 22, Regular, Fill(0x93, 0xC5, 0xFD), 94, 178);
        string[] bullets = ["Torre de Belém e Mosteiro dos Jerónimos", "Bonde 28 subindo pela Alfama", "Pôr do sol no Miradouro da Senhora do Monte", "Um dia inteiro em Sintra"];
        for (var i = 0; i < bullets.Length; i++)
        {
            dc.DrawEllipse(Fill(0x60, 0xA5, 0xFA), null, new Point(108, 290 + i * 76), 7, 7);
            Text(dc, bullets[i], 28, Regular, Brushes.White, 134, 272 + i * 76);
        }
    });

    private static BitmapSource Chart() => Draw(1200, 760, dc =>
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1200, 760));
        Text(dc, "Preço da passagem São Paulo–Lisboa (R$)", 26, Semibold, Fill(0x11, 0x18, 0x27), 70, 50);
        for (var i = 0; i <= 4; i++)
        {
            var y = 640 - i * 120;
            dc.DrawRectangle(Fill(0xE5, 0xE7, 0xEB), null, new Rect(110, y, 1020, 1));
            Text(dc, (3000 + i * 500).ToString("N0", CultureInfo.GetCultureInfo("pt-BR")), 15, Regular, Fill(0x6B, 0x72, 0x80), 50, y - 10);
        }
        int[] values = [4180, 3950, 4420, 3780, 3640, 4050, 3420];
        string[] labels = ["4/10", "9/10", "14/10", "19/10", "24/10", "29/10", "3/11"];
        var points = values.Select((v, i) => new Point(150 + i * 160, 640 - (v - 3000) * 0.24)).ToArray();
        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            ctx.PolyLineTo(points[1..], true, true);
        }
        dc.DrawGeometry(null, new Pen(Fill(0x8B, 0x5C, 0xF6), 4) { LineJoin = PenLineJoin.Round }, line);
        for (var i = 0; i < points.Length; i++)
        {
            dc.DrawEllipse(Brushes.White, new Pen(Fill(0x8B, 0x5C, 0xF6), 3), points[i], 7, 7);
            Text(dc, labels[i], 14, Regular, Fill(0x6B, 0x72, 0x80), points[i].X - 16, 660);
        }
    });

    private static BitmapSource Schedule() => Draw(1280, 760, dc =>
    {
        dc.DrawRectangle(Fill(0xF8, 0xFA, 0xFC), null, new Rect(0, 0, 1280, 760));
        Text(dc, "Roteiro · 10 a 14 de março", 28, Bold, Fill(0x11, 0x18, 0x27), 60, 40);
        string[] days = ["Qua 10", "Qui 11", "Sex 12", "Sáb 13", "Dom 14"];
        string[][] plans =
        [
            ["Chegada e check-in", "Baixa e Praça do Comércio", "Jantar no Bairro Alto"],
            ["Torre de Belém", "Mosteiro dos Jerónimos", "Miradouro da Senhora do Monte"],
            ["Sintra: Palácio da Pena", "Quinta da Regaleira", "Volta de trem"],
            ["Bonde 28 e Alfama", "Castelo de São Jorge", "Fado em Alfama"],
            ["Mercado da Ribeira", "Compras no Chiado", "Arrumar as malas"],
        ];
        (string Name, Color Color)[] periods =
            [("Manhã", Color.FromRgb(0x3B, 0x82, 0xF6)), ("Tarde", Color.FromRgb(0xF9, 0x73, 0x16)), ("Noite", Color.FromRgb(0x8B, 0x5C, 0xF6))];
        for (var d = 0; d < days.Length; d++)
        {
            Text(dc, days[d], 18, Semibold, Fill(0x37, 0x41, 0x51), 80 + d * 236, 110);
            for (var b = 0; b < 3; b++)
            {
                var (period, color) = periods[b];
                var box = new Rect(64 + d * 236, 150 + b * 190, 220, 172);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B)), null, box, 12, 12);
                dc.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(box.X, box.Y, 6, box.Height), 3, 3);
                Paragraph(dc, plans[d][b], 18, box.X + 22, box.Y + 18, 180, Fill(0x11, 0x18, 0x27));
                Text(dc, period, 15, Regular, Fill(0x6B, 0x72, 0x80), box.X + 22, box.Y + 120);
            }
        }
    });

    /// <summary>Uma "foto" de paisagem: céu em degradê, sol, morros e o reflexo na água.</summary>
    private static BitmapSource Photo(int width, int height, bool evening = false) => Draw(width, height, dc =>
    {
        var sky = evening
            ? new LinearGradientBrush(Color.FromRgb(0x1E, 0x1B, 0x4B), Color.FromRgb(0xF9, 0x73, 0x16), 90)
            : new LinearGradientBrush(Color.FromRgb(0x38, 0xBD, 0xF8), Color.FromRgb(0xFD, 0xE6, 0x8A), 90);
        dc.DrawRectangle(sky, null, new Rect(0, 0, width, height * 0.62));
        dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xFF, 0xFF, 0xF7, 0xD6), Color.FromArgb(0x00, 0xFF, 0xF7, 0xD6)), null,
            new Point(width * 0.68, height * 0.42), height * 0.16, height * 0.16);
        void Hills(double baseY, double amplitude, Color color, double phase)
        {
            var hills = new StreamGeometry();
            using (var ctx = hills.Open())
            {
                ctx.BeginFigure(new Point(0, height * 0.62), true, true);
                for (var x = 0; x <= width; x += 20)
                    ctx.LineTo(new Point(x, baseY - amplitude * (0.6 + 0.4 * Math.Sin(x / (width / 5.0) + phase)) * Math.Abs(Math.Sin(x / (width / 2.3) + phase))), true, true);
                ctx.LineTo(new Point(width, height * 0.62), true, true);
            }
            dc.DrawGeometry(new SolidColorBrush(color), null, hills);
        }
        Hills(height * 0.62, height * 0.22, evening ? Color.FromRgb(0x4C, 0x1D, 0x95) : Color.FromRgb(0x47, 0x69, 0x8B), 0.4);
        Hills(height * 0.62, height * 0.13, evening ? Color.FromRgb(0x31, 0x2E, 0x81) : Color.FromRgb(0x2F, 0x6F, 0x4F), 1.9);
        var water = evening
            ? new LinearGradientBrush(Color.FromRgb(0x7C, 0x2D, 0x12), Color.FromRgb(0x1E, 0x1B, 0x4B), 90)
            : new LinearGradientBrush(Color.FromRgb(0x7D, 0xD3, 0xFC), Color.FromRgb(0x0C, 0x4A, 0x6E), 90);
        dc.DrawRectangle(water, null, new Rect(0, height * 0.62, width, height * 0.38));
        for (var i = 0; i < 9; i++)
        {
            var y = height * (0.66 + i * 0.035);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), null, new Rect(width * 0.6 + Math.Sin(i) * 40, y, width * 0.16 - i * 6, 3));
        }
    });

    // Ferramentas de desenho e de imagem

    private static BitmapSource Draw(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            draw(dc);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        // Opaca, como uma captura de tela de verdade.
        var opaque = new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0);
        opaque.Freeze();
        return opaque;
    }

    private static SolidColorBrush Fill(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    private static void Text(DrawingContext dc, string text, double size, Typeface face, Brush brush, double x, double y) =>
        dc.DrawText(new FormattedText(text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, face, size, brush, 1), new Point(x, y));

    private static void Paragraph(DrawingContext dc, string text, double size, double x, double y, double width, Brush brush)
    {
        var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, Regular, size, brush, 1)
        {
            MaxTextWidth = width,
            LineHeight = size * 1.45,
        };
        dc.DrawText(formatted, new Point(x, y));
    }

    private static BitmapSource Crop(BitmapSource image, Int32Rect area)
    {
        var cropped = new CroppedBitmap(image, area);
        cropped.Freeze();
        return cropped;
    }

    private static EditorWindow Prepare(EditorWindow window, double width, double height)
    {
        Offscreen(window, width, height);
        return window;
    }

    private static void Offscreen(Window window, double width, double height)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.Width = width;
        window.Height = height;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        EditorWindowTests.Pump();
        EditorWindowTests.Pump();
    }

    /// <summary>A área interna da janela (sem as bordas do Windows, que no desenho ficariam vazias).</summary>
    private static BitmapSource Render(Window window)
    {
        HideUserFolder(window);
        window.UpdateLayout();
        // O primeiro filho visual da janela é a borda do modelo dela: tem o tamanho da área interna inteira
        // (o conteúdo pode ter margem e ser menor).
        var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var target = new RenderTargetBitmap((int)client.ActualWidth, (int)client.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(window);
        target.Freeze();
        return target;
    }

    /// <summary>
    /// Troca, em todo texto da janela, a pasta dos exemplos e a do usuário pelas de exemplo: as imagens
    /// não mostram o nome de quem gerou. Só mexe nos textos que mudam (senão perderiam a formatação).
    /// </summary>
    private static void HideUserFolder(DependencyObject element)
    {
        if (element is TextBlock block)
        {
            var text = block.Text
                .Replace(DemoFolder, ShownDemoFolder, StringComparison.OrdinalIgnoreCase)
                .Replace(UserFolder, ShownUserFolder, StringComparison.OrdinalIgnoreCase);
            if (text != block.Text)
                block.Text = text;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            HideUserFolder(VisualTreeHelper.GetChild(element, i));
    }

    /// <summary>Um quadro da animação: a janela, reduzida, com o ponteiro do mouse onde o gesto está.</summary>
    private static BitmapSource Shot(EditorWindow window, Point imagePoint, double scale)
    {
        var canvas = window.Surface;
        var at = canvas.TranslatePoint(canvas.FromImage(imagePoint), window);
        var full = WithCursor(Render(window), at);
        var scaled = new TransformedBitmap(full, new ScaleTransform(scale, scale));
        scaled.Freeze();
        return scaled;
    }

    /// <summary>A imagem com a seta do mouse desenhada por cima, em <paramref name="at"/>.</summary>
    private static BitmapSource WithCursor(BitmapSource image, Point at)
    {
        return Draw(image.PixelWidth, image.PixelHeight, dc =>
        {
            dc.DrawImage(image, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
            var arrow = Geometry.Parse("M0,0 L0,17 L4.2,13 L7,19.4 L9.6,18.3 L6.9,12 L12.4,12 Z");
            dc.PushTransform(new TranslateTransform(at.X, at.Y));
            dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.2) { LineJoin = PenLineJoin.Round }, arrow);
            dc.Pop();
        });
    }

    /// <summary>
    /// A janela com a moldura do Windows 11 (barra de título escura com ícone, nome e botões, cantos
    /// arredondados e sombra) sobre um degradê azul e roxo, as cores do ícone do Visor.
    /// </summary>
    private static BitmapSource Framed(BitmapSource window, string? title, Color caption, double corner = 8, double margin = 56)
    {
        var body = new DockPanel { Width = window.PixelWidth, LastChildFill = true };
        if (title is not null)
        {
            var bar = new DockPanel { Height = 32, Background = new SolidColorBrush(caption) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var glyph in new[] { "", "", "" })
            {
                buttons.Children.Add(new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 10,
                    Foreground = Brushes.White,
                    Width = 46,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            DockPanel.SetDock(buttons, Dock.Right);
            bar.Children.Add(buttons);
            var icon = new Image { Source = Theme.AppIcon(), Width = 16, Height = 16, Margin = new Thickness(12, 0, 10, 0) };
            bar.Children.Add(icon);
            bar.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(bar, Dock.Top);
            body.Children.Add(bar);
        }
        body.Children.Add(new Image { Source = window, Width = window.PixelWidth, Height = window.PixelHeight, Stretch = Stretch.None });
        var height = window.PixelHeight + (title is null ? 0 : 32);
        body.Height = height;
        body.Clip = new RectangleGeometry(new Rect(0, 0, window.PixelWidth, height), corner, corner);

        var card = new Grid
        {
            Width = window.PixelWidth,
            Height = height,
            Effect = new DropShadowEffect { BlurRadius = 46, ShadowDepth = 14, Direction = 270, Opacity = 0.5 },
        };
        card.Children.Add(body);
        card.Children.Add(new Border { CornerRadius = new CornerRadius(corner), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)) });

        var stage = new Grid
        {
            Background = new LinearGradientBrush(Color.FromRgb(0x1E, 0x3A, 0x8A), Color.FromRgb(0x4C, 0x1D, 0x95), 35),
            Width = window.PixelWidth + 2 * margin,
            Height = height + 2 * margin,
        };
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        stage.Children.Add(card);
        stage.Measure(new Size(stage.Width, stage.Height));
        stage.Arrange(new Rect(0, 0, stage.Width, stage.Height));
        stage.UpdateLayout();
        var target = new RenderTargetBitmap((int)stage.Width, (int)stage.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(stage);
        return target;
    }

    private static void SavePng(BitmapSource image, string name)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(Output, name));
        encoder.Save(stream);
    }

    /// <summary>
    /// GIF animado em laço, com o tempo de cada quadro. O codificador do Windows grava os quadros mas
    /// ignora tempo e laço (os metadados pedidos somem), então os dois entram direto nos bytes depois.
    /// </summary>
    private static void SaveGif(List<(BitmapSource Frame, int DelayMs)> frames, string name)
    {
        var encoder = new GifBitmapEncoder();
        foreach (var (frame, _) in frames)
            encoder.Frames.Add(BitmapFrame.Create(frame));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        File.WriteAllBytes(Path.Combine(Output, name), WithTiming(stream.ToArray(), [.. frames.Select(f => Math.Max(2, f.DelayMs / 10))]));
    }

    /// <summary>
    /// O GIF com laço infinito (extensão NETSCAPE2.0 logo depois da paleta global) e, antes de cada quadro,
    /// uma extensão de controle com o tempo dele em centésimos de segundo (troca a que já houver).
    /// </summary>
    internal static byte[] WithTiming(byte[] gif, int[] delays)
    {
        var output = new List<byte>(gif.Length + delays.Length * 8 + 19);
        var i = 13; // cabeçalho (6) + descritor da tela (7)
        if ((gif[10] & 0x80) != 0)
            i += 3 * (1 << ((gif[10] & 0x07) + 1)); // paleta global
        output.AddRange(gif[..i]);
        output.AddRange([0x21, 0xFF, 0x0B, .. Encoding.ASCII.GetBytes("NETSCAPE2.0"), 0x03, 0x01, 0x00, 0x00, 0x00]);
        var frame = 0;
        void SkipSubBlocks()
        {
            while (gif[i] != 0)
                i += gif[i] + 1;
            i++; // terminador
        }
        while (i < gif.Length && gif[i] != 0x3B)
        {
            if (gif[i] == 0x21)
            {
                var start = i;
                var label = gif[i + 1];
                i += 2;
                SkipSubBlocks();
                if (label != 0xF9 && !(label == 0xFF && gif[start + 3] == (byte)'N'))
                    output.AddRange(gif[start..i]); // outras extensões ficam; controle e laço antigos saem
            }
            else if (gif[i] == 0x2C)
            {
                var delay = delays[Math.Min(frame++, delays.Length - 1)];
                output.AddRange([0x21, 0xF9, 0x04, 0x04, (byte)(delay & 0xFF), (byte)(delay >> 8), 0x00, 0x00]);
                var start = i;
                var packed = gif[i + 9];
                i += 10;
                if ((packed & 0x80) != 0)
                    i += 3 * (1 << ((packed & 0x07) + 1)); // paleta do quadro
                i++; // tamanho inicial do código LZW
                SkipSubBlocks();
                output.AddRange(gif[start..i]);
            }
            else
            {
                throw new InvalidDataException($"Bloco inesperado no GIF: 0x{gif[i]:X2} na posição {i}");
            }
        }
        output.Add(0x3B);
        return [.. output];
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Visor.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Não achei a pasta do repositório (Visor.slnx)");
    }
}
