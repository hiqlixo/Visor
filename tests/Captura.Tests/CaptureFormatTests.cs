using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Editor;
using Captura.Output;
using Captura.Settings;
using static Captura.Tests.ViewerTests;

namespace Captura.Tests;

/// <summary>O formato dos arquivos das capturas (PNG ou JPEG), escolhido nas configurações.</summary>
[Collection(WindowTests.Name)]
public class CaptureFormatTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Captura-testes", "formato");

    [Fact]
    public void ThePngIsTheDefaultAndJpegWrittenByHandIsAccepted()
    {
        Assert.Equal(".png", new AppSettings().CaptureExtension());
        var jpeg = AppSettings.Parse("""{ "captureFormat": "JPEG" }""", out var rewrite);
        Assert.True(rewrite);
        Assert.Equal(AppSettings.FormatJpeg, jpeg.CaptureFormat);
        Assert.Equal(".jpg", jpeg.CaptureExtension());
        Assert.Equal(AppSettings.FormatPng, AppSettings.Parse("""{ "captureFormat": "gif" }""", out _).CaptureFormat);
        Assert.Equal(AppSettings.FormatPng, AppSettings.Parse("""{ "captureFormat": null }""", out _).CaptureFormat);
    }

    [Fact]
    public void CapturesAreSavedInTheChosenFormatAndTheNewestOneIsFound()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Folder, "pasta");
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            var image = Solid(64, 48, Colors.SteelBlue);
            var png = CaptureOutput.EncodePng(image);

            var asPng = CaptureOutput.SaveFile(image, folder, png, ".png");
            Assert.Equal(".png", Path.GetExtension(asPng));
            Assert.Equal(png, File.ReadAllBytes(asPng)); // o PNG já codificado vai direto

            var asJpeg = CaptureOutput.SaveFile(image, folder, png, ".jpg");
            Assert.Equal(".jpg", Path.GetExtension(asJpeg));
            Assert.StartsWith("Captura ", Path.GetFileName(asJpeg));
            var bytes = File.ReadAllBytes(asJpeg);
            Assert.True(bytes[0] == 0xFF && bytes[1] == 0xD8, "o arquivo .jpg é JPEG de verdade");
            var pixel = PixelAt(asJpeg, 32, 24);
            Assert.True(Math.Abs(pixel.R - Colors.SteelBlue.R) < 8 && Math.Abs(pixel.B - Colors.SteelBlue.B) < 8, $"cor no JPEG: {pixel}");

            // "Editar a última captura" acha a mais nova, seja PNG ou JPEG.
            File.SetLastWriteTimeUtc(asPng, DateTime.UtcNow.AddMinutes(-5));
            Assert.Equal(asJpeg, CaptureOutput.Latest(folder));
            File.SetLastWriteTimeUtc(asPng, DateTime.UtcNow.AddMinutes(5));
            Assert.Equal(asPng, CaptureOutput.Latest(folder));
            Assert.Null(CaptureOutput.Latest(Path.Combine(folder, "não existe")));
        });
    }

    [Fact]
    public void TheJpegQualityStaysInRangeAndChangesTheFile()
    {
        Assert.Equal(90, new AppSettings().JpegQuality);
        Assert.Equal(100, AppSettings.Parse("""{ "jpegQuality": 150 }""", out _).JpegQuality);
        Assert.Equal(10, AppSettings.Parse("""{ "jpegQuality": 0 }""", out _).JpegQuality);
        Sta.Run(() =>
        {
            var folder = Path.Combine(Folder, "qualidade");
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            var image = EditorWindowTests.SampleImage();
            var low = new FileInfo(CaptureOutput.SaveFile(image, folder, extension: ".jpg", quality: 70)).Length;
            var high = new FileInfo(CaptureOutput.SaveFile(image, folder, extension: ".jpg", quality: 100)).Length;
            Assert.True(high > low, $"qualidade 100: {high} bytes; 70: {low} bytes");
        });
    }

    [Fact]
    public void TheEditorSavesANewCaptureInTheChosenFormat()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Folder, "editor");
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            var (savedFolder, savedExtension) = (EditorWindow.SaveFolder, CaptureOutput.Extension);
            EditorWindow.SaveFolder = folder;
            CaptureOutput.Extension = ".jpg";
            var window = EditorWindow.Create(EditorWindowTests.SampleImage(), null);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            EditorWindowTests.Pump();
            try
            {
                var canvas = window.Surface;
                canvas.PointerDown(new Point(650, 600)); // seta: a ferramenta inicial das capturas
                canvas.PointerMove(new Point(820, 330), shift: false);
                canvas.PointerUp();
                EditorWindowTests.Pump();
                Assert.True(window.HasUnsavedChanges);

                window.HandleKeyPress(System.Windows.Input.Key.S, System.Windows.Input.ModifierKeys.Control);
                EditorWindowTests.Pump();
                Assert.False(window.HasUnsavedChanges);
                var path = window.Document.Path!;
                Assert.Equal(folder, Path.GetDirectoryName(path));
                Assert.Equal(".jpg", Path.GetExtension(path));
                var bytes = File.ReadAllBytes(path);
                Assert.True(bytes[0] == 0xFF && bytes[1] == 0xD8, "a captura salva pelo editor é JPEG");
            }
            finally
            {
                window.CloseWithoutSaving();
                EditorWindow.SaveFolder = savedFolder;
                CaptureOutput.Extension = savedExtension;
            }
        });
    }

    private static Color PixelAt(string file, int x, int y)
    {
        using var stream = File.OpenRead(file);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        bgra.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }
}
