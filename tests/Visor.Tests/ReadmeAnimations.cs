using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Board;
using Visor.Capture;
using Visor.Editor;
using Visor.Ink;
using Visor.Output;
using Visor.Recognition;
using Visor.Recording;
using Visor.Scrolling;
using Visor.Selection;

namespace Visor.Tests;

/// <summary>
/// As animações do README: as telas de verdade do Visor, movidas pelos mesmos métodos que o mouse e o teclado chamam, e
/// gravadas pelo <see cref="GifWriter"/>, o mesmo das gravações do app. A faixa de baixo (teclas e legenda) é da
/// animação, não do Visor.
/// </summary>
public partial class ReadmeImages
{
    private static readonly Rect Desk = new(0, 0, 1280, 800);
    private static readonly MonitorInfo DeskMonitor = new(new PixelRect(0, 0, 1280, 800), new PixelRect(0, 0, 1280, 800), true, 1.0);

    /// <summary>
    /// Uma animação: a cena (em pixels dela) reduzida, com cantos arredondados, sobre um fundo liso, o ponteiro por cima e
    /// embaixo a legenda com as teclas. O tempo é o da animação, não o do relógio: gerar devagar não muda nada.
    /// </summary>
    private sealed class Reel : IDisposable
    {
        private const int Step = 40;    // ms por quadro nos movimentos
        private const int Margin = 24;
        private const int Footer = 64;
        private const int ShownWidth = 960;
        private static readonly Color Backdrop = Color.FromRgb(0x2B, 0x2C, 0x7C);

        private readonly GifWriter _gif;
        private readonly double _scale;
        private readonly int _width;
        private readonly int _height;
        private readonly Rect _shown;
        private readonly BitmapSource _background;
        private readonly byte[] _pixels;
        private TimeSpan _time;
        private string _caption = "";
        private string[] _keys = [];
        private double _ripple; // o anel do clique, em pixels da cena

        public Reel(string name, double sceneWidth, double sceneHeight)
        {
            _scale = ShownWidth / sceneWidth;
            _shown = new Rect(Margin, Margin, ShownWidth, Math.Round(sceneHeight * _scale));
            _width = ShownWidth + 2 * Margin;
            _height = (int)_shown.Bottom + Footer;
            _pixels = new byte[_width * _height * 4];
            _gif = new GifWriter(File.Create(Path.Combine(Output, name)), _width, _height);
            _background = ReadmeImages.Draw(_width, _height, dc =>
            {
                dc.DrawRectangle(new SolidColorBrush(Backdrop), null, new Rect(0, 0, _width, _height));
                for (var i = 6; i > 0; i--)
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(14, 0, 0, 0)), null, Rect.Inflate(_shown, i * 2, i * 2), 8 + i * 2, 8 + i * 2);
            });
        }

        /// <summary>O que aparece dentro da moldura, em pixels da cena.</summary>
        public Action<DrawingContext> Scene { get; set; } = _ => { };

        public Point Pointer { get; set; }

        /// <summary>O ponteiro (em volta de 0,0); null = nenhum.</summary>
        public Action<DrawingContext>? Cursor { get; set; } = Arrow;

        public void Caption(string text, params string[] keys) => (_caption, _keys) = (text, keys);

        public void Frame(int ms = Step)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(_background, new Rect(0, 0, _width, _height));
                dc.PushClip(new RectangleGeometry(_shown, 8, 8));
                dc.PushTransform(new MatrixTransform(_scale, 0, 0, _scale, _shown.X, _shown.Y));
                Scene(dc);
                if (_ripple > 0)
                    dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0x54, 0x65, 0xF0)), 4), Pointer, _ripple, _ripple);
                if (Cursor is { } cursor)
                {
                    dc.PushTransform(new TranslateTransform(Pointer.X, Pointer.Y));
                    cursor(dc);
                    dc.Pop();
                }
                dc.Pop();
                dc.Pop();
                DrawCaption(dc);
            }
            var target = new RenderTargetBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.CopyPixels(_pixels, _width * 4, 0);
            _gif.Add(_pixels, _time);
            _time += TimeSpan.FromMilliseconds(ms);
        }

        /// <summary>O ponteiro até <paramref name="to"/>, saindo e chegando devagar; <paramref name="each"/> move o gesto junto.</summary>
        public void MoveTo(Point to, int ms, Action<Point>? each = null)
        {
            var from = Pointer;
            var steps = Math.Max(1, ms / Step);
            for (var i = 1; i <= steps; i++)
            {
                Pointer = from + (to - from) * Ease(i / (double)steps);
                each?.Invoke(Pointer);
                Frame();
            }
        }

        public void Click()
        {
            foreach (var radius in new[] { 9.0, 15, 21 })
            {
                _ripple = radius;
                Frame();
            }
            _ripple = 0;
        }

        public static double Ease(double t) => t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;

        public static void Arrow(DrawingContext dc)
        {
            dc.PushTransform(new ScaleTransform(1.35, 1.35));
            dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.2) { LineJoin = PenLineJoin.Round }, Geometry.Parse("M0,0 L0,17 L4.2,13 L7,19.4 L9.6,18.3 L6.9,12 L12.4,12 Z"));
            dc.Pop();
        }

        /// <summary>A imagem reduzida de uma vez, com a média dos pixels (o DrawImage reduz aos saltos em escalas pequenas).</summary>
        public static BitmapSource Reduced(BitmapSource image, double scale)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            var width = Math.Max(1, (int)Math.Round(image.PixelWidth * scale));
            var height = Math.Max(1, (int)Math.Round(image.PixelHeight * scale));
            using (var dc = visual.RenderOpen())
                dc.DrawImage(image, new Rect(0, 0, width, height));
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();
            return target;
        }

        public void Dispose()
        {
            _gif.Finish(_time);
            _gif.Dispose();
        }

        private void DrawCaption(DrawingContext dc)
        {
            static FormattedText Label(string text, double size) =>
                new(text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, Semibold, size, Brushes.White, 1);
            const double capHeight = 28, gap = 5;
            var text = Label(_caption, 17);
            var caps = _keys.Select(k => Label(k, 14)).ToArray();
            var widths = caps.Select(c => Math.Max(capHeight, Math.Ceiling(c.Width) + 18)).ToArray();
            var total = widths.Sum(w => w + gap) + (caps.Length > 0 ? 9 : 0) + text.Width;
            var x = Math.Round((_width - total) / 2);
            var middle = _shown.Bottom + Footer / 2.0 + 1;
            for (var i = 0; i < caps.Length; i++)
            {
                var cap = new Rect(x, middle - capHeight / 2, widths[i], capHeight);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x16, 0x17, 0x45)), null, new Rect(cap.X, cap.Y + 2, cap.Width, cap.Height), 6, 6);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x54, 0x65, 0xF0)), null, cap, 6, 6);
                dc.DrawText(caps[i], new Point(Math.Round(cap.X + (cap.Width - caps[i].Width) / 2), Math.Round(middle - caps[i].Height / 2)));
                x += widths[i] + gap;
            }
            dc.DrawText(text, new Point(x + (caps.Length > 0 ? 9 : 0), Math.Round(middle - text.Height / 2)));
        }
    }

    /// <summary>O editor numa animação: a janela de verdade na posição <paramref name="origin"/> da cena, e os gestos em pixels da imagem.</summary>
    private sealed class EditorActor(Reel reel, EditorWindow window, Point origin)
    {
        private readonly BitmapSource _title = Snap(TitleBar("Visor — editor", EditorCaption), ((FrameworkElement)VisualTreeHelper.GetChild(window, 0)).ActualWidth, 32);
        private BitmapSource _picture = Render(window);

        public void Draw(DrawingContext dc)
        {
            dc.DrawImage(_title, new Rect(origin.X, origin.Y, _title.PixelWidth, _title.PixelHeight));
            dc.DrawImage(_picture, new Rect(origin.X, origin.Y + 32, _picture.PixelWidth, _picture.PixelHeight));
        }

        public Point At(Point image) => InWindow(window.Surface, window.Surface.FromImage(image));

        public Point CenterOf(FrameworkElement element) => InWindow(element, new Point(element.ActualWidth / 2, element.ActualHeight / 2));

        public void Refresh()
        {
            EditorWindowTests.Pump();
            _picture = Render(window);
        }

        public void Press(Key key)
        {
            window.HandleKeyPress(key, ModifierKeys.None);
            Refresh();
        }

        /// <summary>Vai até <paramref name="from"/>, aperta, arrasta até <paramref name="to"/> e solta.</summary>
        public void Drag(Point from, Point to, int ms)
        {
            reel.MoveTo(At(from), 440);
            window.Surface.PointerDown(from);
            var start = reel.Pointer;
            var end = At(to);
            reel.MoveTo(end, ms, p =>
            {
                var done = (p - start).Length / Math.Max(1, (end - start).Length);
                window.Surface.PointerMove(from + (to - from) * done, shift: false);
                Refresh();
            });
            window.Surface.PointerUp();
            Refresh();
            reel.Frame();
        }

        public void Click(Point at, int ms = 360)
        {
            reel.MoveTo(At(at), ms);
            window.Surface.PointerDown(at);
            window.Surface.PointerUp();
            Refresh();
            reel.Click();
        }

        /// <summary>Uma etiqueta digitada em <paramref name="at"/>.</summary>
        public void Type(Point at, string words)
        {
            reel.MoveTo(At(at), 400);
            window.Surface.PointerDown(at);
            Refresh();
            reel.MoveTo(At(at) + new Vector(-36, 30), 160); // o ponteiro sai de cima do texto
            for (var i = 1; i <= words.Length; i++)
            {
                window.ActiveTextBox!.Text = words[..i];
                window.ActiveTextBox.CaretIndex = i;
                Refresh();
                reel.Frame(60);
            }
            window.CommitText();
            Refresh();
            reel.Frame(400);
        }

        private Point InWindow(UIElement element, Point p)
        {
            var at = element.TranslatePoint(p, (UIElement)VisualTreeHelper.GetChild(window, 0));
            return new Point(origin.X + at.X, origin.Y + 32 + at.Y);
        }
    }

    // A história inteira: atalho, seleção, miniatura, editor, colar na conversa

    private static void StoryAnimation()
    {
        using var reel = new Reel("visor.gif", Desk.Width, Desk.Height);
        var page = Page();
        reel.Scene = dc => dc.DrawImage(page, Desk);
        reel.Pointer = new Point(560, 470);
        reel.Caption("Um atalho, em qualquer programa", "Ctrl", "Shift", "2");
        reel.Frame(1100);

        var area = new PixelRect(40, 96, 1200, 668);
        var overlay = Overlay(page, (560, 470));
        var frozen = Snap(overlay, Desk.Width, Desk.Height);
        reel.Scene = dc => dc.DrawImage(frozen, Desk);
        reel.Cursor = Cross;
        reel.Caption("A tela congela: arraste a área que quiser");
        reel.MoveTo(new Point(area.X, area.Y), 560, p =>
        {
            overlay.PreviewHover(Pixel(p));
            frozen = Snap(overlay, Desk.Width, Desk.Height);
        });
        reel.MoveTo(new Point(area.Right, area.Bottom), 1000, p =>
        {
            overlay.PreviewDrag((area.X, area.Y), Pixel(p));
            frozen = Snap(overlay, Desk.Width, Desk.Height);
        });
        reel.Frame(500);

        var shot = Crop(page, new Int32Rect(area.X, area.Y, area.Width, area.Height));
        var thumbnail = ThumbnailWindow.CreateDetached(shot, DeskMonitor);
        var card = Snap((FrameworkElement)thumbnail.Content);
        var slide = 0.0;
        reel.Cursor = Reel.Arrow;
        reel.Scene = dc =>
        {
            dc.DrawImage(page, Desk);
            dc.DrawImage(card, CardPlace(card, slide));
        };
        reel.Caption("Já está copiado e salvo. Clique na miniatura para anotar");
        foreach (var x in new[] { 150, 80, 36, 12, 0 })
        {
            slide = x;
            reel.Frame();
        }
        reel.MoveTo(new Point(1150, 730), 520);
        thumbnail.Controls.Visibility = Visibility.Visible;
        card = Snap((FrameworkElement)thumbnail.Content);
        reel.Frame(500);
        reel.Click();
        thumbnail.Close();

        var window = Prepare(EditorWindow.Create(shot, null), 1240, 780);
        BitmapSource final;
        try
        {
            // Os pontos abaixo são os da página inteira; a captura começa em area.
            Point On(double x, double y) => new(x - area.X, y - area.Y);
            var actor = new EditorActor(reel, window, new Point(28, 8));
            reel.Scene = dc =>
            {
                dc.DrawImage(page, Desk);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), null, Desk);
                actor.Draw(dc);
            };
            actor.Press(Key.A);
            reel.Caption("Seta", "A");
            reel.Frame(500);
            actor.Drag(On(500, 670), On(398, 520), 440); // a ponta nos € 95 da hospedagem
            reel.Caption("Texto", "T");
            actor.Press(Key.T);
            window.SetTextStyle(look: TextLook.Box);
            actor.Type(On(440, 672), "O maior gasto");
            reel.Caption("Tarja nos dados pessoais", "P");
            actor.Press(Key.P);
            foreach (var (from, to) in HotelSecrets)
                actor.Drag(On(from.X, from.Y), On(to.X, to.Y), 320);
            actor.Press(Key.Escape);
            reel.Caption("Salvar e fechar já copia a imagem");
            reel.MoveTo(actor.CenterOf(window.SaveButton), 640);
            reel.Frame(200);
            reel.Click();
            final = EditorRenderer.Render(window.Document);
        }
        finally
        {
            window.CloseWithoutSaving();
        }

        // Colar numa conversa qualquer.
        var pasted = Reel.Reduced(final, 0.5);
        var sent = false;
        reel.Scene = dc => Chat(dc, sent ? pasted : null);
        reel.Pointer = new Point(720, 742);
        reel.Caption("É só colar", "Ctrl", "V");
        reel.Frame(700);
        sent = true;
        reel.Frame(2600);
    }

    /// <summary>Uma conversa de exemplo, onde a captura é colada.</summary>
    private static void Chat(DrawingContext dc, BitmapSource? image)
    {
        dc.DrawRectangle(Fill(0xEE, 0xF1, 0xF6), null, Desk);
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, Desk.Width, 76));
        dc.DrawEllipse(Fill(0x54, 0x65, 0xF0), null, new Point(62, 38), 22, 22);
        Text(dc, "L", 20, Semibold, Brushes.White, 57, 24);
        Text(dc, "Viagem a Lisboa", 20, Semibold, Fill(0x11, 0x18, 0x27), 100, 14);
        Text(dc, "Bia, Caio e você", 14, Regular, Fill(0x6B, 0x72, 0x80), 100, 42);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(40, 112, 420, 56), 14, 14);
        Text(dc, "Onde dá para economizar na viagem?", 19, Regular, Fill(0x1F, 0x29, 0x37), 62, 127);
        if (image is not null)
        {
            var bubble = new Rect(Desk.Width - 40 - image.PixelWidth - 20, 200, image.PixelWidth + 20, image.PixelHeight + 20);
            dc.DrawRoundedRectangle(Fill(0x54, 0x65, 0xF0), null, bubble, 14, 14);
            dc.DrawImage(image, new Rect(bubble.X + 10, bubble.Y + 10, image.PixelWidth, image.PixelHeight));
        }
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(40, 712, Desk.Width - 80, 56), 28, 28);
        Text(dc, "Mensagem", 18, Regular, Fill(0x9C, 0xA3, 0xAF), 70, 727);
    }

    // A seleção: áreas reconhecidas, a roda, o zoom de 10× e o arrasto com a lupa

    private static void SelectionAnimation()
    {
        using var reel = new Reel("selecao.gif", Desk.Width, Desk.Height);
        var page = Page();
        var overlay = Overlay(page, (640, 470));
        var frozen = Snap(overlay, Desk.Width, Desk.Height);
        reel.Scene = dc => dc.DrawImage(frozen, Desk);
        reel.Cursor = Cross;
        reel.Pointer = new Point(640, 470);
        void Refresh() => frozen = Snap(overlay, Desk.Width, Desk.Height);
        void Hover(Point p)
        {
            overlay.PreviewHover(Pixel(p));
            Refresh();
        }

        reel.Caption("Passe o mouse: o Visor reconhece cartões, botões e campos");
        reel.Frame(500);
        reel.MoveTo(new Point(1120, 300), 760, Hover);
        reel.Frame(900);
        reel.Caption("A roda do mouse passa para a área maior");
        reel.Frame(500);
        overlay.ChangeLevel(1);
        Refresh();
        reel.Frame(1200);

        reel.Caption("Segurado, amplia a tela 10× para acertar o pixel", "Z");
        reel.MoveTo(new Point(84, 338), 520, Hover);
        overlay.ZoomIn();
        Refresh();
        reel.Frame(700);
        reel.MoveTo(new Point(44, 298), 640, Hover);
        reel.Frame(700);
        overlay.ZoomOut(moveCursor: false);
        var corner = new Point(80, 334);
        reel.Pointer = corner;
        overlay.PreviewDrag(Pixel(corner), Pixel(corner));
        Refresh();
        reel.Caption("Arraste: a lupa e o tamanho acompanham");
        reel.Frame(400);
        reel.MoveTo(new Point(642, 613), 1100, p =>
        {
            overlay.PreviewDrag(Pixel(corner), Pixel(p));
            Refresh();
        });
        reel.Frame(1800);
    }

    // O editor: seta que entorta, retângulo, etiqueta, contadores e tarja

    private static void AnnotateAnimation() => InEditor("anotar.gif", (reel, window, actor) =>
    {
        reel.Pointer = actor.At(new Point(640, 640));
        reel.Caption("Seta", "A");
        actor.Press(Key.A);
        reel.Frame(700);
        actor.Drag(new Point(470, 690), new Point(420, 544), 480);
        var middle = ((ArrowAnnotation)window.Document.Annotations[0]).Middle;
        reel.Caption("Puxe o meio e ela entorta");
        actor.Drag(middle, middle + new Vector(44, 4), 400);
        reel.Frame(300);
        reel.Caption("Retângulo", "R");
        actor.Press(Key.R);
        actor.Drag(new Point(74, 492), new Point(650, 536), 480);
        reel.Caption("Texto em etiqueta, com contorno, com sombra ou simples", "T");
        actor.Press(Key.T);
        window.SetTextStyle(look: TextLook.Box);
        actor.Type(new Point(340, 700), "O maior gasto");
        reel.Caption("Contador: cada clique, o próximo número", "N");
        actor.Press(Key.N);
        foreach (var spot in new[] { new Point(54, 199), new Point(54, 514), new Point(1226, 292) })
            actor.Click(spot);
        reel.Caption("Tarja: o que está embaixo não fica na imagem", "P");
        actor.Press(Key.P);
        foreach (var (from, to) in HotelSecrets)
            actor.Drag(from, to, 360);
        actor.Press(Key.Escape);
        reel.Caption("Tudo continua editável, até depois de salvar");
        reel.Frame(2400);
    });

    // A moldura: um F, e os fundos

    private static void FrameAnimation() => InEditor("moldura.gif", (reel, window, actor) =>
    {
        reel.Cursor = null;
        window.Document.Add(new RectangleAnnotation(new Rect(74, 492, 576, 44), EditorPalette.Swatches[0], 5));
        window.Document.SetCrop(new PixelRect(60, 290, 610, 336));
        actor.Refresh();
        reel.Caption("Um recorte da captura");
        reel.Frame(1100);
        reel.Caption("Moldura pronta para publicar", "F");
        actor.Press(Key.F);
        window.ChangeFrame(f => f with { Background = 0, Margin = 1, Corners = 2, Shadow = 2, Ratio = 3 });
        foreach (var background in new[] { 0, 1, 2, 5, 7, 3 })
        {
            window.ChangeFrame(f => f with { Background = background });
            actor.Refresh();
            reel.Frame(background == 0 ? 1300 : 900);
        }
    });

    private static void InEditor(string name, Action<Reel, EditorWindow, EditorActor> act)
    {
        var window = Prepare(EditorWindow.Create(Page(), null), 1296, 868);
        try
        {
            var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
            using var reel = new Reel(name, client.ActualWidth, client.ActualHeight + 32);
            var actor = new EditorActor(reel, window, new Point(0, 0));
            reel.Scene = actor.Draw;
            act(reel, window, actor);
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    }

    // A captura com rolagem: o ScrollStitcher de verdade costurando uma página que rola

    private static void ScrollAnimation()
    {
        using var reel = new Reel("rolagem.gif", Desk.Width, Desk.Height);
        var page = LongPage();
        var region = new PixelRect(60, 110, 720, 560);
        BitmapSource Seen(int top) => Crop(page, new Int32Rect(0, top, region.Width, region.Height));
        static byte[] Bytes(BitmapSource image)
        {
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            return pixels;
        }

        var seen = Seen(0);
        var stitcher = new ScrollStitcher(region.Width, region.Height, Bytes(seen));
        var panel = new ScrollPanel();
        panel.Update(stitcher.Height, "Role para baixo com a roda do mouse, devagar");
        var bar = Snap((FrameworkElement)panel.Content);
        const double small = 0.4;
        BitmapSource Stitched()
        {
            var pixels = stitcher.Compose(out var width, out var height);
            return Reel.Reduced(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4), small);
        }
        var stitched = Stitched();
        reel.Scene = dc =>
        {
            dc.DrawRectangle(Fill(0xD9, 0xDF, 0xEB), null, Desk);
            // O navegador, com a região marcada
            dc.DrawRoundedRectangle(Fill(0xDE, 0xE1, 0xE6), new Pen(Fill(0xB4, 0xBC, 0xCB), 1), new Rect(40, 30, 760, 660), 8, 8);
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(50, 38, 250, 30), 8, 8);
            Text(dc, "Lisboa em 5 dias", 13, Regular, Fill(0x20, 0x21, 0x24), 66, 44);
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(50, 74, 740, 26), 13, 13);
            Text(dc, "exemplo.com.br/viagens/lisboa-em-5-dias", 12.5, Regular, Fill(0x5F, 0x63, 0x68), 70, 78);
            dc.DrawImage(seen, new Rect(region.X, region.Y, region.Width, region.Height));
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(Ui.Palette.Accent), 3), new Rect(region.X - 2, region.Y - 2, region.Width + 4, region.Height + 4));
            dc.DrawImage(bar, new Rect(Math.Round(420 - bar.PixelWidth / 2.0), 706, bar.PixelWidth, bar.PixelHeight));
            // O que já foi costurado
            Text(dc, "A imagem até agora", 18, Semibold, Fill(0x1F, 0x29, 0x37), 880, 34);
            dc.DrawImage(stitched, new Rect(880, 68, stitched.PixelWidth, stitched.PixelHeight));
            dc.DrawRectangle(null, new Pen(Fill(0x8A, 0x94, 0xA8), 1), new Rect(879.5, 67.5, stitched.PixelWidth + 1, stitched.PixelHeight + 1));
        };
        reel.Pointer = new Point(560, 430);
        reel.Caption("Captura com rolagem: marque a área e role", "Ctrl", "Shift", "7");
        reel.Frame(1400);
        var end = page.PixelHeight - region.Height;
        const int steps = 26;
        for (var i = 1; i <= steps; i++)
        {
            seen = Seen((int)Math.Round(end * Reel.Ease(i / (double)steps)));
            Assert.Equal(StitchOutcome.Added, stitcher.Add(Bytes(seen)));
            panel.Update(stitcher.Height, "Continue rolando; Enter conclui");
            bar = Snap((FrameworkElement)panel.Content);
            stitched = Stitched();
            reel.Frame(90);
        }
        Assert.Equal(page.PixelHeight, stitcher.Height);
        reel.Caption("A página inteira, numa imagem só", "Enter");
        reel.Frame(2600);
        panel.Close();
    }

    /// <summary>Uma página comprida, 720 × 1700: os cinco dias do roteiro.</summary>
    private static BitmapSource LongPage() => Draw(720, 1700, dc =>
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 720, 1700));
        Text(dc, "Lisboa em 5 dias", 34, Bold, Fill(0x11, 0x18, 0x27), 40, 34);
        Paragraph(dc, "Um roteiro a pé, com um dia inteiro em Sintra. As distâncias são curtas, mas as ladeiras não: reserve as tardes para os miradouros.", 16, 40, 88, 640, Fill(0x37, 0x41, 0x51));
        (string Title, string Text, Color From, Color To)[] days =
        [
            ("1. Baixa e Chiado", "Chegada, check-in e a Praça do Comércio no fim da tarde. Jantar no Bairro Alto.", Color.FromRgb(0x38, 0xBD, 0xF8), Color.FromRgb(0xFD, 0xE6, 0x8A)),
            ("2. Belém", "Torre, Mosteiro dos Jerónimos e o pastel de nata mais famoso da cidade. Vá cedo.", Color.FromRgb(0xF9, 0x73, 0x16), Color.FromRgb(0xEC, 0x48, 0x99)),
            ("3. Sintra", "Palácio da Pena de manhã, Quinta da Regaleira à tarde. O trem sai do Rossio.", Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0x06, 0xB6, 0xD4)),
            ("4. Alfama", "Bonde 28, Castelo de São Jorge e fado à noite. Compre os ingressos antes.", Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0x3B, 0x82, 0xF6)),
            ("5. Mercado da Ribeira", "Almoço no mercado, compras no Chiado e o último pôr do sol no miradouro.", Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xEF, 0x44, 0x44)),
        ];
        for (var i = 0; i < days.Length; i++)
        {
            var y = 180 + i * 300;
            dc.DrawRoundedRectangle(new LinearGradientBrush(days[i].From, days[i].To, 0), null, new Rect(40, y, 640, 150), 12, 12);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), null, new Point(560 - i * 90, y + 70), 46, 46);
            Text(dc, days[i].Title, 23, Semibold, Fill(0x11, 0x18, 0x27), 40, y + 166);
            Paragraph(dc, days[i].Text, 16, 40, y + 202, 640, Fill(0x37, 0x41, 0x51));
        }
    });

    // OCR em tabela: a seleção com T e o que saiu, colado numa planilha. Precisa do OCR em português do Windows.

    private static void TableAnimation()
    {
        if (!TextRecognition.IsAvailable || !Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Any(l => l.LanguageTag.StartsWith("pt", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine("Sem o OCR em português neste Windows: tabela.gif fica como estava");
            return;
        }
        var area = PixelRect.FromEdges(80, 334, 642, 614);
        if (ReadTable(area) is not var (page, table))
        {
            Console.WriteLine("Nenhuma tabela foi lida inteira: tabela.gif fica como estava");
            return;
        }

        using var reel = new Reel("tabela.gif", Desk.Width, Desk.Height);
        var session = SelectionSession.CreateDetached(Snapshot(page), Selection.SelectionMode.Area, table: false);
        var overlay = Sized(new OverlaySurface(session, DeskMonitor, (400, 300)));
        overlay.PreviewHover((40, 300));
        var frozen = Snap(overlay, Desk.Width, Desk.Height);
        void Refresh() => frozen = Snap(overlay, Desk.Width, Desk.Height);
        reel.Scene = dc => dc.DrawImage(frozen, Desk);
        reel.Cursor = Cross;
        reel.Pointer = new Point(40, 300);
        reel.Caption("Copiar o texto de qualquer coisa na tela", "Ctrl", "Shift", "4");
        reel.Frame(1200);
        session.HandleKey(Key.T);
        overlay.InvalidateVisual();
        Refresh();
        reel.Caption("Agora, como tabela", "T");
        reel.Frame(900);
        reel.MoveTo(new Point(area.X, area.Y), 320, p =>
        {
            overlay.PreviewHover(Pixel(p));
            Refresh();
        });
        reel.MoveTo(new Point(area.Right, area.Bottom), 960, p =>
        {
            overlay.PreviewDrag((area.X, area.Y), Pixel(p));
            Refresh();
        });
        reel.Frame(700);

        string[][] pasted = [];
        reel.Scene = dc => Sheet(dc, pasted);
        reel.Cursor = null;
        reel.Caption("Cole na planilha, com as colunas no lugar", "Ctrl", "V");
        reel.Frame(700);
        pasted = [.. table.Rows];
        reel.Frame(2800);
    }

    /// <summary>
    /// A página com a primeira tabela que o OCR lê inteira. O do Windows às vezes pula uma célula curta (o "€ 60",
    /// em qualquer seleção); o que cada tabela deu sai no registro da execução. Se não for a primeira, é ela que
    /// vai para <see cref="DailyBudget"/>, para as outras imagens mostrarem os mesmos valores.
    /// </summary>
    private static (BitmapSource Page, OcrTable Table)? ReadTable(PixelRect area)
    {
        int[][] budgets = [DailyBudget, [18, 25, 65, 95, 15], [18, 30, 55, 95, 20], [16, 25, 62, 95, 20], [18, 25, 58, 95, 22], [22, 35, 48, 95, 18], [18, 25, 45, 95, 35], [18, 35, 72, 75, 18]];
        (BitmapSource, OcrTable)? found = null;
        foreach (var budget in budgets)
        {
            var page = Page(budget);
            var image = Crop(page, new Int32Rect(area.X, area.Y, area.Width, area.Height));
            var table = Task.Run(() => TextRecognition.RecognizeTableAsync(image, OcrLanguage.Portuguese)).GetAwaiter().GetResult();
            var expected = BudgetRows(budget);
            var whole = table.Rows.Count == expected.Length && table.Rows.Zip(expected).All(pair => pair.First.SequenceEqual(pair.Second));
            Console.WriteLine($"Tabela {string.Join(", ", budget)}: {(whole ? "completa" : "incompleta")}\n{table.ToText()}");
            if (whole)
                found ??= (page, table);
        }
        return found;
    }

    /// <summary>Uma planilha de exemplo, com o que foi colado a partir da B2.</summary>
    private static void Sheet(DrawingContext dc, string[][] cells)
    {
        dc.DrawRectangle(Brushes.White, null, Desk);
        const double left = 60, top = 60, width = 230, height = 52;
        dc.DrawRectangle(Fill(0xF1, 0xF3, 0xF6), null, new Rect(0, 0, Desk.Width, top));
        dc.DrawRectangle(Fill(0xF1, 0xF3, 0xF6), null, new Rect(0, 0, left, Desk.Height));
        for (var c = 0; left + c * width < Desk.Width; c++)
        {
            dc.DrawRectangle(Fill(0xD5, 0xDA, 0xE2), null, new Rect(left + c * width, 0, 1, Desk.Height));
            Text(dc, ((char)('A' + c)).ToString(), 18, Regular, Fill(0x5F, 0x66, 0x73), left + c * width + width / 2 - 6, 17);
        }
        for (var r = 0; top + r * height < Desk.Height; r++)
        {
            dc.DrawRectangle(Fill(0xD5, 0xDA, 0xE2), null, new Rect(0, top + r * height, Desk.Width, 1));
            Text(dc, (r + 1).ToString(CultureInfo.InvariantCulture), 17, Regular, Fill(0x5F, 0x66, 0x73), 22, top + r * height + 14);
        }
        for (var r = 0; r < cells.Length; r++)
        {
            for (var c = 0; c < cells[r].Length; c++)
                Text(dc, cells[r][c], 21, Regular, Fill(0x11, 0x18, 0x27), left + (c + 1) * width + 12, top + (r + 1) * height + 11);
        }
        var marked = cells.Length == 0
            ? new Rect(left + width, top + height, width, height)
            : new Rect(left + width, top + height, cells[0].Length * width, cells.Length * height);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x14, 0x21, 0x73, 0x46)), new Pen(Fill(0x21, 0x73, 0x46), 3), marked);
    }

    // Desenhar na tela: os riscos do ScreenInk por cima de uma página

    private static void InkAnimation()
    {
        using var reel = new Reel("desenhar.gif", Desk.Width, Desk.Height);
        using var ink = new ScreenInk(live: false) { Size = 3 };
        ink.SetActive(true);
        var page = Page();
        List<Point> live = [];
        reel.Scene = dc =>
        {
            dc.DrawImage(page, Desk);
            foreach (var stroke in ink.Strokes)
                ScreenInk.RenderStroke(dc, stroke);
            if (live.Count > 1)
                ScreenInk.RenderStroke(dc, new FreehandAnnotation([.. live], ink.Color, ScreenInk.Widths[ink.Size]));
        };
        void Pen()
        {
            var pixels = InkCursor.Pixels(ink.Color, ScreenInk.Widths[ink.Size], out var size);
            var image = Frozen(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4));
            reel.Cursor = dc => dc.DrawImage(image, new Rect(-size / 2.0, -size / 2.0, size, size));
        }
        void Stroke(int steps, Func<double, Point> path)
        {
            reel.MoveTo(path(0), 440);
            ink.PointerDown(path(0), 1);
            live = [path(0)];
            var pen = path(0);
            for (var i = 1; i <= steps * 4; i++)
            {
                // Quatro pontos do mouse por quadro, com o estabilizador da caneta.
                var at = path(i / (steps * 4.0));
                ink.PointerMove(at);
                pen += (at - pen) * EditorCanvas.Follow(EditorCanvas.PenSmoothing);
                live.Add(pen);
                if (i % 4 != 0)
                    continue;
                reel.Pointer = at;
                reel.Frame();
            }
            ink.PointerUp();
            live = [];
            reel.Frame(200);
        }

        reel.Pointer = new Point(760, 470);
        reel.Caption("Desenhe por cima de qualquer programa", "Ctrl", "Shift", "0");
        reel.Frame(700);
        Pen();
        reel.Frame(400);
        Stroke(22, t => new Point(434 + 142 * Math.Cos(-2.2 + t * 6.9) + 6 * t, 514 + 34 * Math.Sin(-2.2 + t * 6.9)));
        reel.Caption("Os números trocam a cor, a roda muda a espessura", "4");
        ink.Press(InkKey.Color, 3);
        Pen();
        Stroke(14, t => new Point(80 + 512 * t, 146 + 5 * Math.Sin(t * 9)));
        reel.Caption("Os números trocam a cor, a roda muda a espessura", "3");
        ink.Press(InkKey.Color, 2);
        Pen();
        Stroke(12, t => new Point(700 - 96 * t, 430 + 74 * t + 22 * Math.Sin(t * Math.PI)));
        Stroke(9, t => t < 0.5 ? new Point(628 - 48 * t, 478 + 52 * t) : new Point(604 + 64 * (t - 0.5), 504 + 34 * (t - 0.5)));
        reel.Frame(1300);
        reel.Caption("Um Esc apaga tudo", "Esc");
        reel.Frame(400);
        ink.Press(InkKey.Escape, 0);
        reel.Frame(1200);
    }

    // Gravar a tela: a moldura, o painel de verdade e o tamanho que o GifWriter deu

    private static void RecordAnimation()
    {
        using var reel = new Reel("gravar.gif", Desk.Width, Desk.Height);
        var region = new PixelRect(270, 120, 740, 470);
        using var recorded = new MemoryStream();
        using var writer = new GifWriter(recorded, region.Width, region.Height);
        var panel = new RecordingPanel("GIF");
        var bar = Snap((FrameworkElement)panel.Content);
        var content = Bars(0);
        var recording = false;
        BitmapSource? card = null;
        var slide = 0.0;
        reel.Scene = dc =>
        {
            dc.DrawRectangle(Fill(0xD9, 0xDF, 0xEB), null, Desk);
            dc.DrawRoundedRectangle(Fill(0xDE, 0xE1, 0xE6), new Pen(Fill(0xB4, 0xBC, 0xCB), 1), new Rect(250, 60, 780, 550), 8, 8);
            Text(dc, "Gastos da viagem", 15, Semibold, Fill(0x20, 0x21, 0x24), 274, 80);
            dc.DrawImage(content, new Rect(region.X, region.Y, region.Width, region.Height));
            if (recording)
            {
                dc.DrawRectangle(null, new Pen(Fill(0xEF, 0x44, 0x44), 3), new Rect(region.X - 2, region.Y - 2, region.Width + 4, region.Height + 4));
                dc.DrawImage(bar, new Rect(Math.Round(640 - bar.PixelWidth / 2.0), 604, bar.PixelWidth, bar.PixelHeight));
            }
            if (card is not null)
                dc.DrawImage(card, CardPlace(card, slide));
        };
        reel.Pointer = new Point(1100, 690);
        reel.Caption("Grave um pedaço da tela em GIF", "Ctrl", "Shift", "PrtSc");
        reel.Frame(900);
        recording = true;
        const int frames = 60;
        var pixels = new byte[region.Width * region.Height * 4];
        var poster = content;
        for (var i = 0; i < frames; i++)
        {
            if (i == 30)
                reel.Caption("Ou em vídeo MP4, com o som do computador", "Shift", "PrtSc");
            var time = TimeSpan.FromMilliseconds(i * 66);
            content = Bars(Math.Min(1, i / 44.0));
            content.CopyPixels(pixels, region.Width * 4, 0);
            writer.Add(pixels, time);
            panel.Update(time, writer.Bytes);
            bar = Snap((FrameworkElement)panel.Content);
            reel.Frame(66);
        }
        var length = TimeSpan.FromMilliseconds(frames * 66);
        writer.Finish(length);
        recording = false;
        var thumbnail = ThumbnailWindow.CreateDetached(poster, DeskMonitor, $"GIF · {RecordingPanel.Format(length)} · {RecordingPanel.Size(writer.Bytes)}");
        thumbnail.Controls.Visibility = Visibility.Visible;
        card = Snap((FrameworkElement)thumbnail.Content);
        reel.Caption("O arquivo já está copiado: cole ou arraste para a conversa");
        foreach (var x in new[] { 150, 80, 36, 12, 0 })
        {
            slide = x;
            reel.Frame();
        }
        reel.Frame(2400);
        thumbnail.Close();
        panel.Close();
    }

    /// <summary>O que é gravado: um gráfico em que as barras sobem uma depois da outra (<paramref name="t"/> de 0 a 1).</summary>
    private static BitmapSource Bars(double t) => Draw(740, 470, dc =>
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 740, 470));
        Text(dc, "Gasto previsto por dia (€)", 21, Semibold, Fill(0x11, 0x18, 0x27), 40, 28);
        int[] values = [212, 246, 198, 231, 203];
        string[] days = ["Qua", "Qui", "Sex", "Sáb", "Dom"];
        for (var i = 0; i < values.Length; i++)
        {
            var grown = Reel.Ease(Math.Clamp((t - i * 0.13) / 0.48, 0, 1));
            var height = (values[i] - 110) * 2.2 * grown;
            var x = 62 + i * 130;
            if (height > 1)
                dc.DrawRoundedRectangle(Fill(0x54, 0x65, 0xF0), null, new Rect(x, 410 - height, 90, height), 7, 7);
            if (grown > 0)
                Text(dc, Math.Round(values[i] * grown).ToString(CultureInfo.InvariantCulture), 17, Semibold, Fill(0x37, 0x41, 0x51), x + 30, 410 - height - 27);
            Text(dc, days[i], 17, Regular, Fill(0x6B, 0x72, 0x80), x + 28, 420);
        }
        dc.DrawRectangle(Fill(0xCB, 0xD2, 0xDD), null, new Rect(40, 410, 660, 1));
    });

    // Quadro branco: colar, apontar, escrever uma nota e riscar

    private static void BoardAnimation()
    {
        var folder = Path.Combine(DemoFolder, "Quadros-animacao");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var previousFolder = BoardWindow.Folder;
        BoardWindow.Folder = folder;
        var window = new BoardWindow(Path.Combine(folder, "Viagem a Lisboa.quadro"));
        Offscreen(window, 1296, 800);
        try
        {
            var board = window.Board;
            var slide = Reel.Reduced(Slide(), 0.4);
            var chart = Reel.Reduced(Chart(), 0.42);
            window.Document.Add(
                new TextAnnotation(new Point(60, 40), "Viagem a Lisboa", EditorPalette.Swatches[4], 44, TextLook.Plain),
                new ImageAnnotation(new Rect(60, 130, slide.PixelWidth, slide.PixelHeight), slide));
            board.ClearSelection();
            board.View = new BoardView(0, 0, 1);
            EditorWindowTests.Pump();

            var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
            using var reel = new Reel("quadro.gif", client.ActualWidth, client.ActualHeight + 32);
            var title = Snap(TitleBar("Viagem a Lisboa – Quadro – Visor", EditorCaption), client.ActualWidth, 32);
            var picture = Render(window);
            reel.Scene = dc =>
            {
                dc.DrawImage(title, new Rect(0, 0, title.PixelWidth, title.PixelHeight));
                dc.DrawImage(picture, new Rect(0, 32, picture.PixelWidth, picture.PixelHeight));
            };
            var offset = (Vector)board.TranslatePoint(new Point(0, 0), client) + new Vector(0, 32);
            void Refresh()
            {
                EditorWindowTests.Pump();
                picture = Render(window);
            }
            // A vista está em 100% e sem deslocamento: os pontos do quadro são os da tela dele.
            void Drag(Func<double, Point> path, int steps)
            {
                reel.MoveTo(path(0) + offset, 440);
                board.PointerDown(path(0));
                for (var i = 1; i <= steps; i++)
                {
                    board.PointerMove(path(i / (double)steps));
                    reel.Pointer = path(i / (double)steps) + offset;
                    Refresh();
                    reel.Frame();
                }
                board.PointerUp(path(1));
                Refresh();
                reel.Frame();
            }
            // Pela barra, como no clique: a bolinha escolhida aparece marcada.
            void Pick(int color) => window.Swatches.Children.OfType<System.Windows.Controls.RadioButton>().ElementAt(color).IsChecked = true;
            static Func<double, Point> Line(Point from, Point to) => t => from + (to - from) * Reel.Ease(t);

            reel.Pointer = new Point(700, 480);
            reel.Caption("Cole capturas num quadro sem bordas", "Ctrl", "V");
            reel.Frame(1000);
            window.AddImage(chart, new Point(920, 290));
            Refresh();
            reel.Frame(900);
            board.ClearSelection();
            window.SetTool(BoardTool.Arrow);
            Pick(1);
            reel.Caption("As mesmas ferramentas do editor", "A");
            Refresh();
            Drag(Line(new Point(960, 560), new Point(1110, 430)), 12);
            reel.Caption("Notas para o que falta decidir", "N");
            board.ClearSelection(); // a seta desenhada fica selecionada, e a cor seguinte valeria para ela
            window.SetTool(BoardTool.Note);
            Pick(0); // com o preto de fábrica, a nota sai amarela
            Refresh();
            var note = new Point(840, 580);
            reel.MoveTo(note + offset, 440);
            board.PointerDown(note);
            board.PointerUp(note);
            Refresh();
            reel.Click();
            reel.MoveTo(note + offset + new Vector(130, 112), 240);
            const string words = "Comprar a passagem em março";
            for (var i = 2; i <= words.Length + 1; i += 2)
            {
                window.TypingBox!.Text = words[..Math.Min(i, words.Length)];
                window.TypingBox.CaretIndex = window.TypingBox.Text.Length;
                Refresh();
                reel.Frame(60);
            }
            window.EndText();
            board.ClearSelection();
            Refresh();
            reel.Caption("Caneta", "D");
            window.SetTool(BoardTool.Pen);
            Pick(5);
            Refresh();
            Drag(t => new Point(62 + 330 * t, 108 + 5 * Math.Sin(t * 12)), 14);
            reel.Caption("Tudo se move, e o quadro grava sozinho", "V");
            window.SetTool(BoardTool.Select);
            Refresh();
            Drag(Line(new Point(300, 260), new Point(300, 420)), 14);
            board.ClearSelection();
            Refresh();
            reel.Frame(2200);
        }
        finally
        {
            window.Close();
            BoardWindow.Folder = previousFolder;
        }
    }

    // Peças comuns

    private static (int X, int Y) Pixel(Point p) => ((int)Math.Round(p.X), (int)Math.Round(p.Y));

    private static ScreenSnapshot Snapshot(BitmapSource page)
    {
        var pixels = new byte[page.PixelWidth * page.PixelHeight * 4];
        page.CopyPixels(pixels, page.PixelWidth * 4, 0);
        return ScreenSnapshot.FromPixels(DeskMonitor.Bounds, pixels, [DeskMonitor]);
    }

    /// <summary>A seleção de verdade sobre a página, com uma dica que cabe numa tela de 1280.</summary>
    private static OverlaySurface Overlay(BitmapSource page, (int X, int Y) cursor)
    {
        const string hint = "Arraste para selecionar   ·   Clique: a área marcada   ·   Roda: área maior ou menor   ·   Z: ampliar   ·   L: lupa   ·   Esc: cancelar";
        return Sized(new OverlaySurface(SelectionSession.CreateDetached(Snapshot(page), Selection.SelectionMode.Area, hint: hint), DeskMonitor, cursor));
    }

    private static OverlaySurface Sized(OverlaySurface surface)
    {
        surface.Measure(Desk.Size);
        surface.Arrange(Desk);
        return surface;
    }

    /// <summary>O ponteiro da seleção: a cruz do Visor.</summary>
    private static void Cross(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(-11, -1.5, 23, 4));
        dc.DrawRectangle(Brushes.White, null, new Rect(-1.5, -11, 4, 23));
        dc.DrawRectangle(Brushes.Black, null, new Rect(-10, -0.5, 21, 2));
        dc.DrawRectangle(Brushes.Black, null, new Rect(-0.5, -10, 2, 21));
    }

    /// <summary>Onde a miniatura fica: no canto da tela, deslocada enquanto entra.</summary>
    private static Rect CardPlace(BitmapSource card, double slide) =>
        new(Desk.Width - card.PixelWidth - 4 + slide, Desk.Height - card.PixelHeight - 4, card.PixelWidth, card.PixelHeight);

    /// <summary>Um elemento desenhado fora da tela, no tamanho pedido ou no que ele quiser.</summary>
    private static BitmapSource Snap(FrameworkElement element, double width = 0, double height = 0)
    {
        var room = width > 0 ? new Size(width, height) : new Size(double.PositiveInfinity, double.PositiveInfinity);
        element.Measure(room);
        // DesiredSize conta a margem: o desenho sai com ela em volta, como na janela.
        var size = width > 0 ? room : element.DesiredSize;
        element.Arrange(new Rect(size));
        element.UpdateLayout();
        var target = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        target.Render(element);
        target.Freeze();
        return target;
    }
}
