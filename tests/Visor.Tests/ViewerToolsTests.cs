using System.Buffers.Binary;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Output;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>Recursos de visualizador vindos do XnView: girar JPEG sem perda, GIF animado, recorte com proporção, aparar bordas, Explorer.</summary>
[Collection(WindowTests.Name)]
public class ViewerToolsTests
{
    private static readonly Matrix Clockwise = new(0, 1, -1, 0, 0, 0);
    private static readonly Matrix CounterClockwise = new(0, -1, 1, 0, 0, 0);
    private static readonly Matrix Horizontal = new(-1, 0, 0, 1, 0, 0);

    [Fact]
    public void OrientationsComposeLikeTheEditorTurns()
    {
        Assert.Equal(6, ImageFiles.Combine(1, Clockwise));
        Assert.Equal(1, ImageFiles.Combine(6, CounterClockwise));   // foto deitada posta de pé de volta
        Assert.Equal(3, ImageFiles.Combine(1, Clockwise * Clockwise));
        Assert.Equal(1, ImageFiles.Combine(8, Clockwise));
        Assert.Equal(2, ImageFiles.Combine(1, Horizontal));
        Assert.Equal(5, ImageFiles.Combine(6, Horizontal));
        for (var o = 1; o <= 8; o++)
            Assert.Equal(o, ImageFiles.Combine(o, Matrix.Identity));
    }

    [Fact]
    public void RotatedJpegsAreSavedWithoutRecompressing()
    {
        Sta.Run(() =>
        {
            var file = Path.Combine(FreshFolder("jpeg-sem-perda"), "foto.jpg");
            var metadata = new BitmapMetadata("jpg");
            metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
            metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:11:01 09:30:00");
            File.WriteAllBytes(file, EncodeJpeg(Halves(64, 32), metadata));
            var scan = ScanData(File.ReadAllBytes(file));

            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            try
            {
                window.HandleKeyPress(Key.R, ModifierKeys.Control);  // gira para a direita
                window.HandleKeyPress(Key.S, ModifierKeys.Control);  // pasta temporária: salva sem perguntar
                Assert.False(window.HasUnsavedChanges);
                var bytes = File.ReadAllBytes(file);
                Assert.Equal(scan, ScanData(bytes));                  // a imagem em si não foi tocada
                var loaded = ImageFiles.Load(file);
                Assert.Equal(6, ImageFiles.Orientation(loaded.Metadata));
                Assert.Equal((32, 64), (loaded.Pixels.Width, loaded.Pixels.Height));
                Assert.True(PixelAt(loaded.Pixels, 16, 5).R > 200, "a metade vermelha devia estar em cima");
                Assert.Equal("2026:11:01 09:30:00", loaded.Metadata!.GetQuery("/app1/ifd/exif/{ushort=36867}"));

                // Espelhar por cima do giro: continua sem recodificar, orientação 5.
                window.Document.Flip(horizontal: true);
                window.HandleKeyPress(Key.S, ModifierKeys.Control);
                Assert.Equal(scan, ScanData(File.ReadAllBytes(file)));
                Assert.Equal(5, ImageFiles.Orientation(ImageFiles.Load(file).Metadata));

                // Com uma anotação, aí sim recodifica: pixels de pé e orientação 1.
                window.Document.Add(new ArrowAnnotation(new Point(2, 2), new Point(20, 20), Colors.Lime, 3));
                window.HandleKeyPress(Key.S, ModifierKeys.Control);
                Assert.NotEqual(scan, ScanData(File.ReadAllBytes(file)));
                var edited = ImageFiles.Load(file);
                Assert.Equal(1, ImageFiles.Orientation(edited.Metadata));
                Assert.Equal((32, 64), (edited.Pixels.Width, edited.Pixels.Height));

                // Depois de regravado, girar de novo recodifica (o arquivo já tem os pixels do editor).
                window.Document.Undo();
                window.HandleKeyPress(Key.R, ModifierKeys.Control);
                window.HandleKeyPress(Key.S, ModifierKeys.Control);
                var again = ImageFiles.Load(file);
                Assert.Equal(1, ImageFiles.Orientation(again.Metadata));
                Assert.Equal((64, 32), (again.Pixels.Width, again.Pixels.Height));
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void JpegsWithoutExifGetOneAndExifWithoutOrientationIsLeftAlone()
    {
        Sta.Run(() =>
        {
            // Sem metadados nenhum (o WPF grava só o bloco JFIF): ganha um EXIF mínimo.
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Halves(40, 20)));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            var plain = stream.ToArray();
            var turned = ImageFiles.WithOrientation(plain, 6);
            Assert.NotNull(turned);
            Assert.Equal(ScanData(plain), ScanData(turned));
            var file = Path.Combine(FreshFolder("jpeg-sem-exif"), "print.jpg");
            File.WriteAllBytes(file, turned);
            var loaded = ImageFiles.Load(file);
            Assert.Equal(6, ImageFiles.Orientation(loaded.Metadata));
            Assert.Equal((20, 40), (loaded.Pixels.Width, loaded.Pixels.Height));

            // Com EXIF mas sem o campo de orientação: não dá para trocar no lugar (o editor recodifica).
            var dated = new BitmapMetadata("jpg");
            dated.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:11:01 09:30:00");
            var withExif = EncodeJpeg(Halves(40, 20), dated);
            if (ExifHasOrientation(withExif))
                return; // o codificador do Windows já pôs o campo: nada a conferir aqui
            Assert.Null(ImageFiles.WithOrientation(withExif, 6));
        });
    }

    [Fact]
    public void AnimatedGifsKeepPlayingWhenEdited()
    {
        Sta.Run(() =>
        {
            var file = Path.Combine(FreshFolder("gif-animado"), "animado.gif");
            File.WriteAllBytes(file, MakeGif());

            var loaded = ImageFiles.Load(file);
            var animation = Assert.IsType<GifAnimation>(loaded.Animation);
            Assert.Equal(3, animation.Count);
            Assert.Equal([TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(50)], animation.Delays);
            Assert.Equal((4, 4), (loaded.Pixels.Width, loaded.Pixels.Height));
            Assert.Equal((255, 0, 0, 255), Bgra(animation.Bitmap(0), 3, 3));
            Assert.Equal((0, 255, 0, 255), Bgra(animation.Bitmap(1), 3, 3)); // quadro pequeno no canto
            Assert.Equal((255, 0, 0, 255), Bgra(animation.Bitmap(1), 0, 0)); // o resto continua do anterior
            Assert.Equal(0, Bgra(animation.Bitmap(2), 3, 3).A);               // "apagar" do quadro 2: fica transparente
            Assert.Equal((0, 0, 255, 255), Bgra(animation.Bitmap(2), 0, 0));
            Assert.Equal((255, 0, 0, 255), Bgra(animation.Bitmap(2), 1, 1));
            // Um quadro com transparência faz a animação inteira transparente (o fundo xadrez não pisca de um quadro para o outro).
            Assert.True(loaded.Pixels.HasAlpha);

            var window = Offscreen(EditorWindow.Create(loaded));
            try
            {
                Assert.True(window.IsAnimating);
                Assert.True(window.Document.IsAnimated);
                // O timer pode já ter avançado enquanto a janela abria: confere só que passa ao seguinte.
                var shown = window.CurrentFrame;
                window.StepAnimation();
                Assert.Equal((shown + 1) % 3, window.CurrentFrame);
                Assert.Equal(window.CurrentFrame, window.Surface.FrameIndex);
                window.HandleKeyPress(Key.R, ModifierKeys.Control); // girar vale para todos os quadros, e continua tocando
                Assert.True(window.IsAnimating);
                Assert.Equal(3, window.Document.FrameCount);
                // O verde do canto de baixo à direita, girado no sentido do relógio, vai para o canto de baixo à esquerda.
                Assert.Equal(((byte)0, (byte)255, (byte)0), PixelAt(window.Document.FramePixels(1), 0, 3));
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void FixedRatioCropsKeepTheShapeAndStayInsideTheImage()
    {
        var bounds = new Rect(0, 0, 400, 300);
        Assert.Equal(new Rect(10, 10, 200, 150), Geometry2D.RatioRect(new Point(10, 10), new Point(210, 100), 4.0 / 3, bounds));
        Assert.Equal(new Rect(10, 10, 142, 189), Geometry2D.RatioRect(new Point(10, 10), new Point(60, 200), 4.0 / 3, bounds)); // mais alto: em pé
        Assert.Equal(new Rect(300, 200, 100, 75), Geometry2D.RatioRect(new Point(300, 200), new Point(500, 260), 4.0 / 3, bounds)); // parou na borda
        Assert.Equal(new Rect(100, 100, 150, 150), Geometry2D.RatioRect(new Point(250, 250), new Point(100, 160), 1, bounds));    // para cima e à esquerda

        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(Solid(400, 300, Colors.SteelBlue), null));
            try
            {
                window.HandleKeyPress(Key.C, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.CropOptions.Visibility);
                Assert.Equal(Visibility.Collapsed, window.Swatches.Visibility);
                window.CropOptions.Children.OfType<System.Windows.Controls.RadioButton>().Single(b => (string)b.Tag == "16:9").IsChecked = true;
                Assert.Equal(16.0 / 9, window.Surface.CropRatio);

                window.Surface.PointerDown(new Point(20, 20));
                window.Surface.PointerMove(new Point(340, 60), shift: false);
                window.Surface.PointerUp();
                Assert.Equal(new PixelRect(20, 20, 320, 180), window.Document.Crop);

                window.HandleKeyPress(Key.A, ModifierKeys.None);
                Assert.Equal(Visibility.Visible, window.Swatches.Visibility);
                Assert.Equal(Visibility.Collapsed, window.CropOptions.Visibility);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void TrimBordersCutsPlainMarginsDespiteJpegNoise()
    {
        Sta.Run(() =>
        {
            // Margem branca com ruído leve (como num JPEG) em volta de um retângulo azul.
            int width = 200, height = 160;
            var random = new Random(3);
            var bgra = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    var inside = x >= 50 && x < 150 && y >= 40 && y < 120;
                    bgra[i] = inside ? (byte)230 : (byte)(250 - random.Next(6));
                    bgra[i + 1] = inside ? (byte)80 : (byte)(250 - random.Next(6));
                    bgra[i + 2] = inside ? (byte)30 : (byte)(250 - random.Next(6));
                }
            }
            var pixels = ImagePixels.FromBgra(bgra, width, height, hasAlpha: false);
            Assert.Equal(new PixelRect(50, 40, 100, 80), pixels.TrimBorders(pixels.Full));
            Assert.True(ImagePixels.From(Solid(30, 30, Colors.White)).TrimBorders(new PixelRect(0, 0, 30, 30)).IsEmpty);

            // Pelo editor: vira o recorte, e dá para desfazer.
            var window = Offscreen(EditorWindow.Create(pixels.Bitmap, null));
            try
            {
                window.TrimBorders();
                Assert.Equal(new PixelRect(50, 40, 100, 80), window.Document.Crop);
                window.TrimBorders();                           // já aparada: nada muda
                Assert.Equal(new PixelRect(50, 40, 100, 80), window.Document.Crop);
                window.HandleKeyPress(Key.Z, ModifierKeys.Control);
                Assert.Equal(new PixelRect(0, 0, width, height), window.Document.Crop);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void RevealAndCopyPathUseTheOpenFile()
    {
        Sta.Run(() =>
        {
            var file = Path.Combine(FreshFolder("explorer"), "arquivo.png");
            File.WriteAllBytes(file, CaptureOutput.EncodePng(Solid(50, 40, Colors.Orange)));
            var revealed = new List<string>();
            var copied = new List<string>();
            EditorWindow.Reveal = revealed.Add;
            EditorWindow.SetClipboardText = copied.Add;
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            var capture = Offscreen(EditorWindow.Create(Solid(50, 40, Colors.Orange), null));
            try
            {
                window.RevealFile();
                window.CopyPath();
                Assert.Equal([file], revealed);
                Assert.Equal([file], copied);
                Assert.True(window.RevealButton.IsEnabled);

                capture.RevealFile();                            // captura ainda sem arquivo: só avisa
                capture.CopyPath();
                Assert.Single(revealed);
                Assert.False(capture.CopyPathButton.IsEnabled);
            }
            finally
            {
                EditorWindow.Reveal = CaptureOutput.RevealInExplorer;
                EditorWindow.SetClipboardText = Clipboard.SetText;
                window.CloseWithoutSaving();
                capture.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void RendersTheCropOptionsWithASizeLabel()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                window.Width = window.MinWidth; // a barra tem de caber na largura mínima
                EditorWindowTests.Pump();
                window.HandleKeyPress(Key.C, ModifierKeys.None);
                window.CropOptions.Children.OfType<System.Windows.Controls.RadioButton>().Single(b => (string)b.Tag == "4:3").IsChecked = true;
                window.Surface.PointerDown(new Point(120, 90));
                window.Surface.PointerMove(new Point(520, 300), shift: false);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "recorte-proporcao.png");
                window.Surface.CancelGesture();
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    /// <summary>Os bytes da imagem comprimida (do marcador SOS em diante), para ver se foi recodificada.</summary>
    internal static byte[] ScanData(byte[] jpeg)
    {
        var pos = 2;
        while (jpeg[pos + 1] != 0xDA)
            pos += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(pos + 2));
        return jpeg[pos..];
    }

    private static bool ExifHasOrientation(byte[] jpeg)
    {
        var frame = BitmapFrame.Create(new MemoryStream(jpeg), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return ((BitmapMetadata)frame.Metadata).ContainsQuery("/app1/ifd/{ushort=274}");
    }

    internal static (int R, int G, int B, int A) Bgra(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return (pixel[2], pixel[1], pixel[0], pixel[3]);
    }

    /// <summary>
    /// GIF de 4×4 com três quadros: tudo vermelho (200 ms); verde 2×2 no canto de baixo, que depois
    /// é apagado (atraso 0, vira 100 ms); azul 1×1 no canto de cima (50 ms).
    /// </summary>
    internal static byte[] MakeGif()
    {
        var gif = new List<byte>();
        void Add(params byte[] bytes) => gif.AddRange(bytes);
        void Short(int value) => Add((byte)value, (byte)(value >> 8));
        void Frame(int left, int top, int width, int height, byte color, int delay, int disposal)
        {
            Add(0x21, 0xF9, 4, (byte)(disposal << 2));
            Short(delay);
            Add(0, 0);
            Add(0x2C);
            Short(left);
            Short(top);
            Short(width);
            Short(height);
            Add(0, 2); // sem paleta própria; LZW começa com 2 bits
            var data = Lzw(Enumerable.Repeat(color, width * height).ToArray());
            Add((byte)data.Length);
            Add(data);
            Add(0);
        }

        Add("GIF89a"u8.ToArray());
        Short(4);
        Short(4);
        Add(0b1001_0001, 0, 0);                         // paleta global de 4 cores
        Add(0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255);  // preto, vermelho, verde, azul
        Frame(0, 0, 4, 4, 1, 20, 1);
        Frame(2, 2, 2, 2, 2, 0, 2);
        Frame(0, 0, 1, 1, 3, 5, 1);
        Add(0x3B);
        return [.. gif];
    }

    /// <summary>LZW sem compressão de verdade: um código de limpar a cada 2 pixels, então todo código tem 3 bits.</summary>
    private static byte[] Lzw(byte[] pixels)
    {
        var codes = new List<int>();
        for (var i = 0; i < pixels.Length; i++)
        {
            if (i % 2 == 0)
                codes.Add(4);
            codes.Add(pixels[i]);
        }
        codes.Add(5);
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var code in codes)
        {
            buffer |= code << bits;
            bits += 3;
            for (; bits >= 8; bits -= 8, buffer >>= 8)
                bytes.Add((byte)buffer);
        }
        if (bits > 0)
            bytes.Add((byte)buffer);
        return [.. bytes];
    }
}
