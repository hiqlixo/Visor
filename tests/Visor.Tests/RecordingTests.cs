using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Recording;
using Visor.Settings;
using Visor.Tray;

namespace Visor.Tests;

/// <summary>Gravar a tela em GIF e MP4 (seção 29 do CLAUDE.md).</summary>
[Collection(WindowTests.Name)]
public class RecordingTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Visor-testes", "gravacao");

    [Fact]
    public void TheGifKeepsOnlyWhatChangedAndTheTimeOfEachFrame()
    {
        Sta.Run(() =>
        {
            const int w = 120, h = 80;
            var path = Fresh("quadros.gif");
            var page = Fill(w, h, (x, y) => x is >= 60 and < 100 && y is >= 40 and < 60 ? 0x202020u : 0xFFFFFFu);
            var square = (byte[])page.Clone();
            Paint(square, w, 10, 10, 20, 20, 0xFF0000);
            // Um degradê com muito mais de 256 cores: passa pelo corte da mediana.
            var gradient = Fill(w, h, (x, y) => (uint)(x * 2 << 16 | y * 3 << 8 | (x + y)));

            using (var stream = File.Create(path))
            using (var gif = new GifWriter(stream, w, h))
            {
                gif.Add(page, TimeSpan.Zero);
                gif.Add(square, TimeSpan.FromMilliseconds(100));
                gif.Add(square, TimeSpan.FromMilliseconds(150)); // igual: só alonga o anterior
                gif.Add(gradient, TimeSpan.FromMilliseconds(300));
                gif.Finish(TimeSpan.FromMilliseconds(500));
                Assert.Equal(3, gif.Frames);
            }

            var bytes = File.ReadAllBytes(path);
            Assert.Equal("GIF89a"u8.ToArray(), bytes[..6]);
            Assert.Equal(0x3B, bytes[^1]);
            var animation = ImageFiles.Load(path).Animation;
            Assert.NotNull(animation);
            Assert.Equal(3, animation.Frames.Length);
            Assert.Equal([100, 200, 200], animation.Delays.Select(d => (int)d.TotalMilliseconds));

            // Cores exatas quando cabem na paleta, e o que não mudou continua da tela anterior (transparência).
            Assert.Equal((255, 255, 255), Rgb(animation.Frames[0], 5, 5));
            Assert.Equal((0x20, 0x20, 0x20), Rgb(animation.Frames[0], 80, 50));
            Assert.Equal((255, 0, 0), Rgb(animation.Frames[1], 20, 20));
            Assert.Equal((0x20, 0x20, 0x20), Rgb(animation.Frames[1], 80, 50));
            Assert.Equal((255, 255, 255), Rgb(animation.Frames[1], 5, 5));
            // O degradê (9.600 cores em 255) sai aproximado, mas perto.
            long error = 0;
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var (r, g, b) = Rgb(animation.Frames[2], x, y);
                    var worst = Math.Max(Math.Abs(r - x * 2), Math.Max(Math.Abs(g - y * 3), Math.Abs(b - (x + y))));
                    Assert.True(worst <= 28, $"({x},{y}) = {r},{g},{b}");
                    error += worst;
                }
            }
            Assert.True(error / (w * h) <= 10, $"erro médio {error / (w * h)}");
        });
    }

    [Fact]
    public void AStillScreenMakesASmallGif()
    {
        // 10 s a 15 quadros/s sem nada mudar ocupam o mesmo que um quadro só.
        const int w = 640, h = 360;
        var frame = Fill(w, h, (x, y) => (x / 40 + y / 40) % 2 == 0 ? 0xF0F0F0u : 0x3B82F6u);
        long Write(string name, int frames)
        {
            var path = Fresh(name);
            using (var stream = File.Create(path))
            using (var gif = new GifWriter(stream, w, h))
            {
                for (var i = 0; i < frames; i++)
                    gif.Add(frame, TimeSpan.FromMilliseconds(i * 66.7));
                gif.Finish(TimeSpan.FromSeconds(10));
                Assert.Equal(1, gif.Frames);
            }
            return new FileInfo(path).Length;
        }
        Assert.Equal(Write("um-quadro.gif", 1), Write("parada.gif", 150));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheVideoIsH264InMp4RightSideUp(bool hardware) => Sta.Run(() =>
    {
        const int w = 320, h = 240, fps = 30;
        var path = Fresh(hardware ? "video-placa.mp4" : "video-windows.mp4");
        var partial = path + ".parcial"; // como a gravação: o contêiner vem do atributo, não da extensão
        File.Delete(partial);
        // Metade de cima vermelha e de baixo azul (pega vídeo de ponta-cabeça e vermelho trocado com azul), e um quadrado que anda.
        using (var video = new Mp4Writer(partial, w, h, fps, hardware))
        {
            for (var i = 0; i < 45; i++)
            {
                var frame = Fill(w, h, (x, y) => y < h / 2 ? 0xFF0000u : 0x0000FFu);
                Paint(frame, w, i * 5, 100, 40, 40, 0xFFFFFF);
                video.Add(frame, TimeSpan.FromSeconds(i / (double)fps));
            }
            video.Finish(TimeSpan.FromSeconds(1.5));
        }
        File.Move(partial, path, overwrite: true);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal("ftyp"u8.ToArray(), bytes[4..8]);
        Assert.Contains("moov", System.Text.Encoding.ASCII.GetString(bytes));

        var (duration, top, bottom) = ReadVideo(path, TimeSpan.FromMilliseconds(500), w / 2 + 60, 40, w / 2 + 60, 200).GetAwaiter().GetResult();
        Assert.InRange(duration.TotalSeconds, 1.3, 1.7);
        Assert.True(top.R > 180 && top.B < 80, $"em cima: {top}");
        Assert.True(bottom.B > 180 && bottom.R < 80, $"embaixo: {bottom}");
    });

    [Fact]
    public void EachVideoFrameLastsUntilTheNextOne() => Sta.Run(() =>
    {
        // Quadros em intervalos irregulares (um quadro pulado, uma pausa da tela): o vídeo tem o tempo real.
        var path = Fresh("irregular.mp4");
        using (var video = new Mp4Writer(path, 160, 120, 30, hardware: false))
        {
            video.Add(Fill(160, 120, (_, _) => 0xFF0000u), TimeSpan.Zero);
            video.Add(Fill(160, 120, (_, _) => 0x00FF00u), TimeSpan.FromSeconds(0.1));
            video.Add(Fill(160, 120, (_, _) => 0x0000FFu), TimeSpan.FromSeconds(1.0));
            video.Finish(TimeSpan.FromSeconds(1.5));
        }
        var (duration, middle, _) = ReadVideo(path, TimeSpan.FromSeconds(0.5), 80, 60, 80, 60).GetAwaiter().GetResult();
        Assert.InRange(duration.TotalSeconds, 1.4, 1.6);
        Assert.True(middle.G > 180 && middle.R < 80, $"aos 0,5 s: {middle}"); // o verde fica de 0,1 a 1,0 s
        var (_, end, _) = ReadVideo(path, TimeSpan.FromSeconds(1.3), 80, 60, 80, 60).GetAwaiter().GetResult();
        Assert.True(end.B > 180 && end.G < 80, $"aos 1,3 s: {end}");
    });

    [Fact]
    public void ATallVideoAlsoWorks()
    {
        // Um monitor em pé (1080 × 1920): o codificador do Windows aceita o lado maior até 4096?
        var path = Fresh("em-pe.mp4");
        using (var video = new Mp4Writer(path, 1080, 1920, 30, hardware: false))
        {
            var frame = Fill(1080, 1920, (x, y) => (uint)(y / 8 << 8));
            for (var i = 0; i < 10; i++)
                video.Add(frame, TimeSpan.FromSeconds(i / 30.0));
            video.Finish(TimeSpan.FromSeconds(10 / 30.0));
        }
        Assert.True(new FileInfo(path).Length > 1000);
    }

    [Fact]
    public void Nv12IsBt709WithTheTvRange()
    {
        var bgra = Fill(4, 2, (x, _) => x < 2 ? 0xFFFFFFu : 0x000000u);
        var nv12 = new byte[4 * 2 * 3 / 2];
        Mp4Writer.ToNv12(bgra, nv12, 4, 2);
        Assert.Equal(new byte[] { 235, 235, 16, 16, 235, 235, 16, 16 }, nv12[..8]);
        Assert.Equal(new byte[] { 128, 128, 128, 128 }, nv12[8..]);
        var red = Fill(2, 2, (_, _) => 0xFF0000u);
        var nv = new byte[6];
        Mp4Writer.ToNv12(red, nv, 2, 2);
        Assert.InRange(nv[0], 60, 66);   // Y do vermelho no BT.709: 63
        Assert.InRange(nv[4], 100, 104); // U: 102
        Assert.InRange(nv[5], 238, 240); // V: 240
    }

    [Fact]
    public void TheVideoSizeFitsTheEncoder()
    {
        Assert.Equal((1920, 1080), ScreenRecording.VideoSizes(1921, 1081)[0]); // lados pares
        Assert.Equal([(4096, 1152), (3840, 1080), (1920, 540)], ScreenRecording.VideoSizes(5120, 1440)); // dois monitores
        Assert.Equal((1440, 2560), ScreenRecording.VideoSizes(1440, 2560)[0]); // em pé, cabe
        Assert.Equal([(2560, 1440), (1920, 1080)], ScreenRecording.VideoSizes(2560, 1440));
        Assert.Equal((16, 16), ScreenRecording.VideoSizes(17, 17)[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordsAPieceOfTheScreen(bool gif) => Sta.Run(() =>
    {
        var format = gif ? RecordingFormat.Gif : RecordingFormat.Mp4;
        // Sem moldura nem painel: nada aparece na frente de quem usa o PC. A tela parada dá um arquivo pequeno.
        var folder = Path.Combine(Folder, "sessao-" + format);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        ScreenRecording.Headless = true;
        try
        {
            var options = new RecordingOptions(format, format == RecordingFormat.Gif ? 15 : 30, Cursor: true, folder, "Gravação de teste");
            var running = Task.Run(() => ScreenRecording.RunAsync(new PixelRect(0, 0, 200, 120), options));
            // O relógio só anda depois de o codificador abrir (o da placa de vídeo leva até ~0,8 s no PC).
            WaitStarted(running);
            Thread.Sleep(400);
            ScreenRecording.Current!.TogglePause();
            Thread.Sleep(500); // não conta no tempo
            ScreenRecording.Current!.TogglePause();
            Thread.Sleep(600);
            ScreenRecording.Current!.Stop();
            var result = running.GetAwaiter().GetResult();
            Assert.NotNull(result);
            Assert.Null(ScreenRecording.Current);
            Assert.Equal(Path.Combine(folder, "Gravação de teste" + options.Extension), result.Path);
            Assert.Equal([result.Path], Directory.GetFiles(folder)); // o ".parcial" virou o arquivo
            Assert.InRange(result.Duration.TotalSeconds, 0.8, 1.4);
            Assert.Equal(200, result.Poster.PixelWidth);
            Assert.Equal(120, result.Poster.PixelHeight);
            if (format == RecordingFormat.Gif)
            {
                var frame = BitmapFrame.Create(new Uri(result.Path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Assert.Equal(200, frame.PixelWidth);
            }
            else
            {
                var (duration, _, _) = ReadVideo(result.Path, TimeSpan.Zero, 1, 1, 1, 1).GetAwaiter().GetResult();
                Assert.InRange(duration.TotalSeconds, 0.8, 1.4);
            }

            // Cancelar não deixa arquivo.
            var cancelled = Task.Run(() => ScreenRecording.RunAsync(new PixelRect(0, 0, 64, 64), options with { Name = "Cancelada" }));
            WaitStarted(cancelled);
            Thread.Sleep(300);
            ScreenRecording.Current!.Cancel();
            Assert.Null(cancelled.GetAwaiter().GetResult());
            Assert.Equal([result.Path], Directory.GetFiles(folder));
        }
        finally
        {
            ScreenRecording.Headless = false;
        }
    });

    private static void WaitStarted(Task running)
    {
        var limit = DateTime.UtcNow.AddSeconds(15);
        while (ScreenRecording.Current is null && !running.IsCompleted && DateTime.UtcNow < limit)
            Thread.Sleep(10);
        if (running.IsCompleted)
            running.GetAwaiter().GetResult(); // a exceção de quem falhou ao começar
        Assert.NotNull(ScreenRecording.Current);
        Assert.True(ScreenRecording.Current.Started.Wait(TimeSpan.FromSeconds(15)), "a gravação não começou");
    }

    [Fact]
    public void TheFrameGrabberDrawsTheScreenWithThePointer()
    {
        using var grabber = new FrameGrabber(new PixelRect(0, 0, 64, 48), 64, 48, cursor: true);
        var buffer = new byte[grabber.FrameBytes];
        grabber.Grab(buffer);
        grabber.Grab(buffer); // o mesmo DIB de novo
        using var smaller = new FrameGrabber(new PixelRect(0, 0, 128, 96), 64, 48, cursor: true); // reduzido pelo GDI
        smaller.Grab(buffer);
    }

    [Fact]
    public void PanelTextsAndDefaults()
    {
        Assert.Equal("0:07", RecordingPanel.Format(TimeSpan.FromSeconds(7.9)));
        Assert.Equal("12:34", RecordingPanel.Format(new TimeSpan(0, 12, 34)));
        Assert.Equal("1:02:03", RecordingPanel.Format(new TimeSpan(1, 2, 3)));
        Assert.Equal("340 KB", RecordingPanel.Size(340 * 1024));
        Assert.Equal("4,2 MB", RecordingPanel.Size(4_400_000));

        var settings = new AppSettings();
        Assert.Equal(["Ctrl+Shift+PrintScreen"], settings.Hotkeys["recordGif"]);
        Assert.Equal(["Shift+PrintScreen"], settings.Hotkeys["recordVideo"]);
        Assert.Equal((15, 30, true), (settings.RecordGifFps, settings.RecordVideoFps, settings.RecordCursor));
        var fixedUp = AppSettings.Parse("""{ "recordGifFps": 500, "recordVideoFps": 1 }""", out var rewrite);
        Assert.True(rewrite);
        Assert.Equal((50, 10), (fixedUp.RecordGifFps, fixedUp.RecordVideoFps));
        Assert.Equal("Ctrl+Shift+PrtSc", MenuCommands.Shortcut(settings, "recordGif"));
        Assert.Contains(MenuCommands.Captures, c => c.Command == "recordVideo" && c.Capture);
    }

    /// <summary>A duração do vídeo e a cor de dois pontos de um quadro, pelo próprio Windows (Windows.Media.Editing).</summary>
    private static async Task<(TimeSpan Duration, Color Top, Color Bottom)> ReadVideo(string path, TimeSpan at, int x1, int y1, int x2, int y2)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var clip = await Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        var composition = new Windows.Media.Editing.MediaComposition();
        composition.Clips.Add(clip);
        using var image = await composition.GetThumbnailAsync(at, 0, 0, Windows.Media.Editing.VideoFramePrecision.NearestFrame);
        using var stream = image.AsStream();
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return (clip.OriginalDuration, ColorAt(frame, x1, y1), ColorAt(frame, x2, y2));
    }

    private static Color ColorAt(BitmapSource image, int x, int y)
    {
        var (r, g, b) = Rgb(image, Math.Min(x, image.PixelWidth - 1), Math.Min(y, image.PixelHeight - 1));
        return Color.FromRgb((byte)r, (byte)g, (byte)b);
    }

    private static (int R, int G, int B) Rgb(BitmapSource image, int x, int y)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        converted.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return (pixel[2], pixel[1], pixel[0]);
    }

    /// <summary>Quadro BGRA (alfa 0, como o BitBlt deixa) com a cor 0xRRGGBB de cada pixel.</summary>
    private static byte[] Fill(int width, int height, Func<int, int, uint> color)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
                BitConverter.TryWriteBytes(pixels.AsSpan((y * width + x) * 4), color(x, y) & 0xFFFFFF);
        }
        return pixels;
    }

    private static void Paint(byte[] pixels, int width, int left, int top, int w, int h, uint color)
    {
        var height = pixels.Length / 4 / width;
        for (var y = top; y < Math.Min(height, top + h); y++)
        {
            for (var x = left; x < Math.Min(width, left + w); x++)
                BitConverter.TryWriteBytes(pixels.AsSpan((y * width + x) * 4), color);
        }
    }

    private static string Fresh(string name)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name);
        File.Delete(path);
        return path;
    }
}
