using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Captura.Editor;

/// <summary>
/// Imprimir a imagem do editor: a janela de impressão do Windows (impressora, cópias, papel, "Microsoft Print to
/// PDF") e uma página com a imagem centralizada dentro de uma margem. Imagem larga já sugere a página deitada.
/// Nunca amplia além de 96 dpi (um print pequeno fica do tamanho que tem na tela, como no PDF do lote).
/// </summary>
internal static class ImagePrinting
{
    /// <summary>Margem em volta da imagem, em DIPs (1/96 de polegada): 1,27 cm, fora da área que a impressora não alcança.</summary>
    public const double Margin = 48;

    /// <summary>Onde a imagem fica na página (DIPs): centralizada, reduzida para caber dentro da margem, nunca ampliada.</summary>
    public static Rect Fit(double imageWidth, double imageHeight, double pageWidth, double pageHeight, double margin = Margin)
    {
        double room = Math.Max(1, pageWidth - 2 * margin), roomHeight = Math.Max(1, pageHeight - 2 * margin);
        var scale = Math.Min(1, Math.Min(room / Math.Max(1, imageWidth), roomHeight / Math.Max(1, imageHeight)));
        double width = imageWidth * scale, height = imageHeight * scale;
        return new Rect((pageWidth - width) / 2, (pageHeight - height) / 2, width, height);
    }

    /// <summary>A página pronta para imprimir: a imagem suavizada no lugar de <see cref="Fit"/>.</summary>
    public static DrawingVisual Page(BitmapSource image, double pageWidth, double pageHeight)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using var dc = visual.RenderOpen();
        dc.DrawImage(image, Fit(image.PixelWidth, image.PixelHeight, pageWidth, pageHeight));
        return visual;
    }

    /// <summary>Abre a janela de impressão e imprime. False se a pessoa desistiu.</summary>
    public static bool Print(BitmapSource image, string title)
    {
        var dialog = new PrintDialog { UserPageRangeEnabled = false };
        if (image.PixelWidth > image.PixelHeight && dialog.PrintTicket is { } ticket)
            ticket.PageOrientation = PageOrientation.Landscape;
        if (dialog.ShowDialog() != true)
            return false;
        // A área já vem do papel e da orientação escolhidos na janela.
        dialog.PrintVisual(Page(image, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight), title);
        return true;
    }
}
