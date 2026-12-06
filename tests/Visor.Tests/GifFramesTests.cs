using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Editor;
using Visor.Output;
using Visor.Preview;
using Visor.Recording;
using static Visor.Tests.ViewerTests;
using static Visor.Tests.ViewerToolsTests;

namespace Visor.Tests;

/// <summary>GIF animado no editor (quadros editáveis), vídeo na pré-visualização e o selo das capturas recentes.</summary>
[Collection(WindowTests.Name)]
public class GifFramesTests
{
    private static readonly Color[] Colors4 = [Colors.Red, Colors.Lime, Colors.Blue, Colors.White];

    /// <summary>Quatro quadros lisos de 8 × 8 (vermelho, verde, azul, branco), de 100, 200, 300 e 400 ms.</summary>
    private static GifAnimation FourFrames()
    {
        var frames = Colors4.Select(color =>
        {
            var bgra = new byte[8 * 8 * 4];
            for (var i = 0; i < bgra.Length; i += 4)
                (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = (color.B, color.G, color.R, 255);
            return ImagePixels.FromBgra(bgra, 8, 8, hasAlpha: false);
        }).ToList();
        return GifAnimation.FromFrames(frames, [.. Enumerable.Range(1, 4).Select(i => TimeSpan.FromMilliseconds(i * 100))]);
    }

    /// <summary>Preto em cima à esquerda nos quadros 2 e 3; amarelo embaixo à direita só no 4.</summary>
    private static EditorDocument Document()
    {
        var animation = FourFrames();
        var document = new EditorDocument(animation.Frame(0), null, null, animation);
        document.Add(new RectangleAnnotation(new Rect(0, 0, 4, 4), Colors.Black, 1, ShapeFill.Solid) { Frames = new FrameSpan(1, 2) });
        document.Add(new RectangleAnnotation(new Rect(4, 4, 4, 4), Colors.Yellow, 1, ShapeFill.Solid) { Frames = new FrameSpan(3, 3) });
        return document;
    }

    private static (int R, int G, int B) At(EditorDocument document, int frame, int x, int y)
    {
        var (r, g, b, _) = Bgra(EditorRenderer.Render(document, frame), x, y);
        return (r, g, b);
    }

    private static (int R, int G, int B) Rgb(Color color) => (color.R, color.G, color.B);

    [Fact]
    public void BigGifsKeepTheirFramesCompressed() => Sta.Run(() =>
    {
        var bytes = MakeGif();
        GifAnimation Decode(long? limit) =>
            GifAnimation.TryCreate(new GifBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), "teste.gif", limit)!;
        var raw = Decode(null);
        var packed = Decode(0);
        Assert.False(raw.Packed);
        Assert.True(packed.Packed);
        Assert.Equal(raw.Count, packed.Count);
        Assert.Equal(raw.Delays, packed.Delays);
        for (var i = 0; i < raw.Count; i++)
        {
            Assert.Equal(raw.Bgra(i), packed.Bgra(i));
            Assert.Equal(raw.Frame(i).Bgra, packed.Frame(i).Bgra);
        }
        // Mudar todos os quadros continua comprimido, e cada um muda sozinho.
        var turned = packed.Map((_, pixels) => ImagePixels.FromBgra([.. pixels.Bgra.Select(b => (byte)(255 - b))], pixels.Width, pixels.Height, pixels.HasAlpha), parallel: true);
        Assert.True(turned.Packed);
        Assert.Equal((byte)(255 - raw.Bgra(2)[0]), turned.Bgra(2)[0]);
    });

    [Fact]
    public void AnnotationsFollowTheirFramesWhenFramesChange() => Sta.Run(() =>
    {
        var document = Document();
        Assert.Equal(Rgb(Colors.Red), At(document, 0, 1, 1));
        Assert.Equal(Rgb(Colors.Black), At(document, 1, 1, 1));
        Assert.Equal(Rgb(Colors.Black), At(document, 2, 1, 1));
        Assert.Equal(Rgb(Colors.White), At(document, 3, 1, 1));
        Assert.Equal(Rgb(Colors.Yellow), At(document, 3, 6, 6));
        Assert.Equal(Rgb(Colors.Blue), At(document, 2, 6, 6));

        // Apagar o 2º quadro: o preto fica só no azul (agora o 2º), o amarelo continua no branco.
        Assert.True(document.RemoveFrames([1]));
        Assert.Equal(3, document.FrameCount);
        Assert.Equal(new FrameSpan(1, 1), document.Annotations[0].Frames);
        Assert.Equal(new FrameSpan(2, 2), document.Annotations[1].Frames);
        Assert.Equal(Rgb(Colors.Black), At(document, 1, 1, 1));
        Assert.Equal(Rgb(Colors.Yellow), At(document, 2, 6, 6));
        Assert.Equal([100, 300, 400], document.Animation!.Delays.Select(d => (int)d.TotalMilliseconds));
        document.Undo();
        Assert.Equal(4, document.FrameCount);
        Assert.Equal(Rgb(Colors.Lime), At(document, 1, 6, 6));

        // Apagar os dois quadros do preto leva ele junto; todos os quadros não dá.
        Assert.True(document.RemoveFrames([1, 2]));
        Assert.Single(document.Annotations);
        document.Undo();
        Assert.False(document.RemoveFrames([0, 1, 2, 3]));
        Assert.Equal(2, document.Annotations.Count);

        // De trás para a frente: as anotações acompanham os quadros delas.
        document.ReverseFrames();
        Assert.Equal(Rgb(Colors.White), At(document, 0, 1, 1));
        Assert.Equal(Rgb(Colors.Yellow), At(document, 0, 6, 6));
        Assert.Equal(Rgb(Colors.Black), At(document, 2, 1, 1));
        Assert.Equal(Rgb(Colors.Red), At(document, 3, 1, 1));
        Assert.Equal([400, 300, 200, 100], document.Animation!.Delays.Select(d => (int)d.TotalMilliseconds));
        document.Undo();

        // Duplicar o 2º: a cópia vem logo depois, e o preto passa por ela também.
        document.DuplicateFrame(1);
        Assert.Equal(5, document.FrameCount);
        Assert.Equal(new FrameSpan(1, 3), document.Annotations[0].Frames);
        Assert.Equal(new FrameSpan(4, 4), document.Annotations[1].Frames);
        Assert.Equal(Rgb(Colors.Lime), At(document, 2, 6, 6));
        Assert.Equal([100, 200, 200, 300, 400], document.Animation!.Delays.Select(d => (int)d.TotalMilliseconds));
        document.Undo();

        // Tempo: arredonda a 10 ms, nunca abaixo de 20 ms; a velocidade vale para todos.
        document.SetDelays([0], TimeSpan.FromMilliseconds(5));
        Assert.Equal(20, document.Animation!.Delays[0].TotalMilliseconds);
        document.SetDelays([0, 3], TimeSpan.FromMilliseconds(1234));
        Assert.Equal([1230, 200, 300, 1230], document.Animation!.Delays.Select(d => (int)d.TotalMilliseconds));
        document.ChangeSpeed(2);
        Assert.Equal([620, 100, 150, 620], document.Animation!.Delays.Select(d => (int)d.TotalMilliseconds));

        // Em todos os quadros: o preto aparece no primeiro também.
        document.SetFrames([0], null);
        Assert.Null(document.Annotations[0].Frames);
        Assert.Equal(Rgb(Colors.Black), At(document, 0, 1, 1));

        // Novas anotações com "só neste quadro".
        document.NewFrames = new FrameSpan(2, 2);
        document.Add(new RectangleAnnotation(new Rect(4, 0, 4, 4), Colors.Black, 1, ShapeFill.Solid));
        Assert.Equal(new FrameSpan(2, 2), document.Annotations[^1].Frames);
        Assert.Equal(Rgb(Colors.Black), At(document, 2, 6, 1));
        Assert.Equal(Rgb(Colors.Lime), At(document, 1, 6, 1));
    });

    [Fact]
    public void EditingKeepsEveryFrame() => Sta.Run(() =>
    {
        var document = Document();
        document.Rotate(clockwise: true);
        Assert.Equal(4, document.FrameCount);
        Assert.Equal(Rgb(Colors.Blue), At(document, 2, 1, 1));
        document.Flatten();
        Assert.Empty(document.Annotations);
        Assert.Equal(4, document.FrameCount);
        // O preto, que estava em cima à esquerda, girou para cima à direita e agora faz parte dos quadros 2 e 3.
        Assert.Equal(Rgb(Colors.Black), At(document, 1, 6, 1));
        Assert.Equal(Rgb(Colors.Red), At(document, 0, 6, 1));
    });

    [Fact]
    public void SavesEveryFrameAsGif() => Sta.Run(() =>
    {
        var document = Document();
        var path = Path.Combine(FreshFolder("gif-quadros"), "editado.gif");
        File.WriteAllBytes(path, EditorWindow.EncodeGif(document));

        var loaded = ImageFiles.Load(path);
        var animation = Assert.IsType<GifAnimation>(loaded.Animation);
        Assert.Equal(4, animation.Count);
        Assert.Equal([100, 200, 300, 400], animation.Delays.Select(d => (int)d.TotalMilliseconds));
        Assert.Equal((255, 0, 0, 255), Bgra(animation.Bitmap(0), 1, 1));
        Assert.Equal((0, 0, 0, 255), Bgra(animation.Bitmap(1), 1, 1));
        Assert.Equal((0, 0, 255, 255), Bgra(animation.Bitmap(2), 6, 6));
        Assert.Equal((255, 255, 0, 255), Bgra(animation.Bitmap(3), 6, 6));
        Assert.Equal((255, 255, 255, 255), Bgra(animation.Bitmap(3), 1, 1));
        Assert.False(animation.HasAlpha);
    });

    [Fact]
    public void TransparentGifsStayTransparent() => Sta.Run(() =>
    {
        // Dois quadros: o primeiro com um buraco no meio, o segundo inteiro. Com transparência, cada quadro
        // apaga o anterior (descarte 2): o buraco não pode ficar com a cor do quadro de antes.
        var full = new byte[4 * 4 * 4];
        for (var i = 0; i < full.Length; i += 4)
            (full[i], full[i + 1], full[i + 2], full[i + 3]) = (0, 0, 255, 255);
        var holed = (byte[])full.Clone();
        holed[(1 * 4 + 1) * 4 + 3] = 0;
        using var output = new MemoryStream();
        var writer = new GifWriter(output, 4, 4, transparency: true);
        writer.Add(full, TimeSpan.Zero);
        writer.Add(holed, TimeSpan.FromMilliseconds(100));
        writer.Finish(TimeSpan.FromMilliseconds(200));

        var path = Path.Combine(FreshFolder("gif-transparente"), "buraco.gif");
        File.WriteAllBytes(path, output.ToArray());
        var animation = Assert.IsType<GifAnimation>(ImageFiles.Load(path).Animation);
        Assert.Equal(2, animation.Count);
        Assert.True(animation.HasAlpha);
        Assert.Equal(255, Bgra(animation.Bitmap(0), 1, 1).A);
        Assert.Equal(0, Bgra(animation.Bitmap(1), 1, 1).A);
        Assert.Equal((255, 0, 0, 255), Bgra(animation.Bitmap(1), 2, 2));
    });

    [Fact]
    public void TheEditorEditsFrames() => Sta.Run(() =>
    {
        var path = Path.Combine(FreshFolder("gif-editor"), "animado.gif");
        File.WriteAllBytes(path, EditorWindow.EncodeGif(Document()));
        var window = Offscreen(EditorWindow.Create(ImageFiles.Load(path)));
        try
        {
            Assert.True(window.IsAnimating);
            window.Pause();
            Assert.False(window.IsAnimating);
            window.ShowFrame(0, follow: true);
            window.StepFrame(1);
            Assert.Equal(1, window.CurrentFrame);
            Assert.Equal(1, window.Surface.FrameIndex);
            window.StepFrame(-2); // dá a volta
            Assert.Equal(3, window.CurrentFrame);

            // Marcar dois quadros e apagar.
            window.SelectFrames([1, 2]);
            Assert.Equal([1, 2], window.SelectedFrames);
            window.DeleteFrames();
            Assert.Equal(2, window.Document.FrameCount);
            window.Document.Undo();
            Assert.Equal(4, window.Document.FrameCount);

            // Um retângulo desenhado no 3º quadro e depois deixado só nele.
            window.ShowFrame(2, follow: true);
            window.Document.Add(new RectangleAnnotation(new Rect(0, 4, 4, 4), Colors.Black, 1, ShapeFill.Solid));
            Assert.Null(window.Document.Annotations[^1].Frames);
            window.Surface.Select(window.Document.Annotations.Count - 1);
            window.SetAnnotationFrames(EditorWindow.SpanChoice.OnlyHere);
            Assert.Equal(new FrameSpan(2, 2), window.Document.Annotations[^1].Frames);
            window.SetAnnotationFrames(EditorWindow.SpanChoice.FromHere);
            Assert.Equal(new FrameSpan(2, 3), window.Document.Annotations[^1].Frames);

            // Num outro quadro, a anotação que não aparece nele sai da seleção.
            window.ShowFrame(0, follow: true);
            Assert.Empty(window.Surface.Selection);

            window.DuplicateFrame();
            Assert.Equal(5, window.Document.FrameCount);
            Assert.Equal(1, window.CurrentFrame);
            window.ChangeSpeed(0.5);
            Assert.Equal(200, window.Document.Animation!.Delays[0].TotalMilliseconds);
            window.ReverseFrames();
            Assert.Equal(3, window.CurrentFrame);

            EditorWindowTests.Pump();
            EditorWindowTests.SaveWindow(window, "gif-quadros.png");
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    });

    [Fact]
    public void PreviewsVideos()
    {
        var folder = FreshFolder("previa-video");
        var path = Path.Combine(folder, "gravacao.mp4");
        Sta.Run(() =>
        {
            using var video = new Mp4Writer(path, 160, 120, 30, hardware: false);
            var frame = new byte[160 * 120 * 4];
            for (var i = 0; i < 30; i++)
            {
                for (var p = 0; p < frame.Length; p += 4)
                    (frame[p], frame[p + 1], frame[p + 2], frame[p + 3]) = (0, (byte)(i * 8), 200, 255);
                video.Add(frame, TimeSpan.FromSeconds(i / 30.0));
            }
            video.Finish(TimeSpan.FromSeconds(1));
        });
        Assert.Equal(PreviewKind.Video, FilePreview.KindOf(path));
        Assert.True(VideoFiles.IsVideo(path));
        Assert.Equal(PreviewKind.Image, FilePreview.KindOf(Path.ChangeExtension(path, ".gif")));

        Sta.Run(() =>
        {
            PreviewWindow.Offscreen = true;
            var source = new object();
            try
            {
                PreviewWindow.Toggle(path, source);
                var window = PreviewWindow.Current!;
                PumpUntil(() => window.Loading.IsFaulted || (window.Loading.IsCompleted && window.Shown?.Path == path));
                if (window.Loading.Exception is { } error)
                    throw error;
                Assert.Equal(PreviewKind.Video, window.Shown!.Kind);
                if (window.Shown.Video is { } info) // as propriedades vêm do Windows; numa máquina sem elas, a janela usa 16:9
                {
                    Assert.Equal((160, 120), (info.Width, info.Height));
                    Assert.InRange(info.Duration.TotalSeconds, 0.8, 1.2);
                }
                window.ToggleVideo();
                EditorWindowTests.Pump();
                Assert.True(window.HandleKey(System.Windows.Input.Key.Space));
                Assert.Null(PreviewWindow.Current);
            }
            finally
            {
                PreviewWindow.CloseIfOpen();
                PreviewWindow.Offscreen = false;
            }
        });
        // Fechar solta o arquivo (o vídeo não fica preso pelo player).
        File.Delete(path);
    }

    [Fact]
    public void RecentCapturesMarkGifsAndVideos()
    {
        var folder = FreshFolder("recentes-midia");
        var png = Path.Combine(folder, "Captura a.png");
        var gif = Path.Combine(folder, "Captura b.gif");
        var mp4 = Path.Combine(folder, "Captura c.mp4");
        File.WriteAllBytes(gif, MakeGif());
        Sta.Run(() =>
        {
            File.WriteAllBytes(png, CaptureOutput.EncodePng(new WriteableBitmap(16, 16, 96, 96, PixelFormats.Bgra32, null)));
            using var video = new Mp4Writer(mp4, 64, 64, 10, hardware: false);
            var frame = new byte[64 * 64 * 4];
            for (var i = 0; i < 10; i++)
                video.Add(frame, TimeSpan.FromSeconds(i / 10.0));
            video.Finish(TimeSpan.FromSeconds(1));
        });
        Assert.Equal(RecentWindow.MediaKind.Still, RecentWindow.KindOf(png));
        Assert.Equal(RecentWindow.MediaKind.Gif, RecentWindow.KindOf(gif));
        Assert.Equal(RecentWindow.MediaKind.Video, RecentWindow.KindOf(mp4));

        Sta.Run(() =>
        {
            var peeked = RecentWindow.Peek(gif);
            Assert.Equal((4, 4), (peeked.Width, peeked.Height));
            Assert.Equal(TimeSpan.FromMilliseconds(350), peeked.Length);
            Assert.Null(RecentWindow.Peek(png).Length);

            var opened = new List<string>();
            var videos = new List<string>();
            var (openInEditor, openVideo) = (RecentWindow.OpenInEditor, RecentWindow.OpenVideo);
            RecentWindow.OpenInEditor = opened.Add;
            RecentWindow.OpenVideo = videos.Add;
            var window = RecentWindow.CreateForTest(folder);
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                PumpUntil(() => window.Files.Count == 3);
                PumpUntil(() => window.ThumbnailsReady, 15000);
                Assert.Contains(mp4, window.Files);
                window.OpenFile(mp4);
                window.OpenFile(gif);
                Assert.Equal([mp4], videos);
                Assert.Equal([gif], opened);
                EditorWindowTests.SaveWindow(window, "recentes-selos.png");
            }
            finally
            {
                (RecentWindow.OpenInEditor, RecentWindow.OpenVideo) = (openInEditor, openVideo);
                window.Close();
            }
        });
    }
}
