using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;
using Captura.Editor;

namespace Captura.Tests;

public class PixelatorTests
{
    [Fact]
    public void EachBlockBecomesItsAverage()
    {
        // 4×2 pixels; o canal azul vale 0, 10, 20... da esquerda para a direita, linha a linha.
        var source = new byte[4 * 2 * 4];
        for (var i = 0; i < 8; i++)
            source[i * 4] = (byte)(i * 10);
        var output = Pixelator.Pixelate(source, 4, new PixelRect(0, 0, 4, 2), block: 2);
        // Bloco da esquerda: (0 + 10 + 40 + 50) / 4 = 25; da direita: (20 + 30 + 60 + 70) / 4 = 45.
        Assert.Equal(new byte[] { 25, 25, 45, 45, 25, 25, 45, 45 }, Enumerable.Range(0, 8).Select(i => output[i * 4]).ToArray());
        Assert.All(Enumerable.Range(0, 8), i => Assert.Equal(255, output[i * 4 + 3]));
    }

    [Fact]
    public void PartialBlocksAtTheEdgeAverageOnlyWhatExists()
    {
        var source = new byte[3 * 1 * 4];
        source[0] = 10;
        source[4] = 20;
        source[8] = 90;
        var output = Pixelator.Pixelate(source, 3, new PixelRect(0, 0, 3, 1), block: 2);
        Assert.Equal(new byte[] { 15, 15, 90 }, new[] { output[0], output[4], output[8] });
    }
}

public class EditorDocumentTests
{
    [Fact]
    public void UndoAndRedoWalkThroughTheHistory()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(MakeImage(10, 10), null);
            var red = new RectangleAnnotation(new Rect(1, 1, 4, 4), Colors.Red, 3);
            document.Add(red);
            document.SetCrop(new PixelRect(2, 2, 5, 5));
            document.Replace(0, red.WithColor(Colors.Blue));
            Assert.Equal(3, document.Version);

            document.Undo();
            Assert.Equal(Colors.Red, ((RectangleAnnotation)document.Annotations[0]).Color);
            document.Undo();
            Assert.Equal(new PixelRect(0, 0, 10, 10), document.Crop);
            document.Redo();
            Assert.Equal(new PixelRect(2, 2, 5, 5), document.Crop);

            // Uma edição nova apaga o que dava para refazer.
            document.Remove(0);
            Assert.False(document.CanRedo);
            Assert.Empty(document.Annotations);
        });
    }

    [Fact]
    public void RenderWithoutAnnotationsKeepsTheExactPixelsOfTheCrop()
    {
        Sta.Run(() =>
        {
            var image = MakeImage(8, 6);
            var document = new EditorDocument(image, null);
            document.SetCrop(new PixelRect(2, 1, 4, 3));
            var result = EditorRenderer.Render(document);

            Assert.Equal(4, result.PixelWidth);
            Assert.Equal(3, result.PixelHeight);
            var expected = new byte[4 * 3 * 4];
            image.CopyPixels(new Int32Rect(2, 1, 4, 3), expected, 16, 0);
            var actual = new byte[4 * 3 * 4];
            result.CopyPixels(actual, 16, 0);
            for (var i = 0; i < expected.Length; i += 4)
                Assert.Equal((expected[i], expected[i + 1], expected[i + 2]), (actual[i], actual[i + 1], actual[i + 2]));
        });
    }

    [Fact]
    public void PixelateAnnotationHidesTheOriginalPixels()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(MakeImage(8, 8), null);
            document.Add(new PixelateAnnotation(new Rect(0, 0, 8, 8), BlockSize: 8));
            var result = EditorRenderer.Render(document);
            var pixels = new byte[8 * 8 * 4];
            result.CopyPixels(pixels, 32, 0);
            // Bloco único: todos os pixels iguais.
            Assert.All(Enumerable.Range(0, 64), i => Assert.Equal(pixels[0], pixels[i * 4]));
        });
    }

    /// <summary>Imagem de teste com um valor diferente em cada pixel.</summary>
    internal static BitmapSource MakeImage(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 4] = (byte)(i * 7);
            pixels[i * 4 + 1] = (byte)(i * 13);
            pixels[i * 4 + 2] = (byte)(255 - i * 3);
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}

public class AnnotationTests
{
    [Fact]
    public void LineHitTestUsesDistanceToTheSegment()
    {
        var line = new LineAnnotation(new Point(0, 0), new Point(100, 0), Colors.Red, 4);
        Assert.True(line.HitTest(new Point(50, 3), tolerance: 2));
        Assert.False(line.HitTest(new Point(50, 10), tolerance: 2));
        Assert.False(line.HitTest(new Point(110, 0), tolerance: 2));
    }

    [Fact]
    public void OffsetMovesWithoutChangingTheOriginal()
    {
        var box = new RectangleAnnotation(new Rect(10, 10, 20, 20), Colors.Red, 3);
        var moved = (RectangleAnnotation)box.Offset(new Vector(5, -5));
        Assert.Equal(new Rect(15, 5, 20, 20), moved.Rect);
        Assert.Equal(new Rect(10, 10, 20, 20), box.Rect);
    }

    [Fact]
    public void PixelateHasNoColor()
    {
        var pixelate = new PixelateAnnotation(new Rect(0, 0, 10, 10), 8);
        Assert.Same(pixelate, pixelate.WithColor(Colors.Blue));
    }

    [Fact]
    public void SnapAngleGoesToTheNearest45Degrees()
    {
        var snapped = Geometry2D.SnapAngle(new Point(0, 0), new Point(10, 1));
        Assert.Equal(0, snapped.Y, precision: 6);
        Assert.Equal(Math.Sqrt(101), snapped.X, precision: 6);
        var diagonal = Geometry2D.SnapAngle(new Point(0, 0), new Point(10, 9));
        Assert.Equal(diagonal.X, diagonal.Y, precision: 6);
    }

    [Fact]
    public void SnapSquareKeepsTheDirection()
    {
        Assert.Equal(new Point(-30, 30), Geometry2D.SnapSquare(new Point(0, 0), new Point(-30, 12)));
    }
}

/// <summary>O WPF exige thread STA para desenhar; o xUnit roda os testes em MTA.</summary>
internal static class Sta
{
    public static void Run(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            ExceptionDispatchInfo.Capture(error).Throw();
    }
}
