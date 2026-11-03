using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Recognition;
using ZXing;
using ZXing.QrCode;

namespace Captura.Tests;

public class RecognitionTests
{
    [Fact]
    public async Task OcrReadsPortugueseAndEnglishFromAScreenshotSizedImage()
    {
        BitmapSource? image = null;
        Sta.Run(() => image = TextImage(["Prova de residência 2027", "Hello World 12345"], fontSize: 15));
        var text = await TextRecognition.RecognizeAsync(image!);
        Assert.Contains("Prova de residência 2027", text);
        // Só o pt-BR está instalado: ele lê inglês, mas o dicionário puxa "Hello" para "Helio".
        Assert.Contains("World 12345", text);
    }

    [Fact]
    public async Task EnglishTextIsReadAgainWithTheEnglishDictionary()
    {
        if (!TextRecognition.HasEnglish)
            return; // o inglês do OCR não está instalado neste Windows: o automático continua em português
        BitmapSource? image = null;
        Sta.Run(() => image = TextImage(["Hello, the patient was admitted to the hospital", "with fever and abdominal pain for three days."], fontSize: 15));
        var auto = await TextRecognition.RecognizeAsync(image!);
        Assert.Contains("Hello", auto); // o dicionário do português lia "Helio"
        var english = await TextRecognition.RecognizeAsync(image!, language: OcrLanguage.English);
        Assert.Contains("Hello", english);
    }

    [Fact]
    public void LanguageGuessCountsTheCommonWordsOfEachLanguage()
    {
        Assert.True(TextRecognition.LooksEnglish("The patient was admitted with fever and abdominal pain."));
        Assert.False(TextRecognition.LooksEnglish("O paciente foi internado com febre e dor abdominal após o check-up do follow-up."));
        Assert.False(TextRecognition.LooksEnglish("Hello World")); // curto demais para saber
    }

    [Fact]
    public void ReadsAQrCode()
    {
        BitmapSource? image = null;
        Sta.Run(() => image = QrImage("https://exemplo.com.br/teste?x=1"));
        Assert.Equal("https://exemplo.com.br/teste?x=1", TextRecognition.ReadCode(image!));
    }

    [Fact]
    public void ImageWithoutCodeReturnsNull()
    {
        BitmapSource? image = null;
        Sta.Run(() => image = TextImage(["Só texto aqui"], fontSize: 15));
        Assert.Null(TextRecognition.ReadCode(image!));
    }

    internal static BitmapSource TextImage(string[] lines, double fontSize)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 420, 30 + lines.Length * fontSize * 2));
            for (var i = 0; i < lines.Length; i++)
            {
                var text = new FormattedText(lines[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), fontSize, Brushes.Black, 1);
                dc.DrawText(text, new Point(12, 12 + i * fontSize * 2));
            }
        }
        return Render(visual, 420, (int)(30 + lines.Length * fontSize * 2));
    }

    private static BitmapSource QrImage(string content)
    {
        var matrix = new QRCodeWriter().encode(content, BarcodeFormat.QR_CODE, 220, 220);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 300, 300));
            for (var y = 0; y < matrix.Height; y++)
            {
                for (var x = 0; x < matrix.Width; x++)
                {
                    if (matrix[x, y])
                        dc.DrawRectangle(Brushes.Black, null, new Rect(40 + x, 40 + y, 1, 1));
                }
            }
        }
        return Render(visual, 300, 300);
    }

    private static BitmapSource Render(Visual visual, int width, int height)
    {
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }
}
