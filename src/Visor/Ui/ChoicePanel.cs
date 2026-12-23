using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Visor.Ui;

/// <summary>Opções lado a lado num trilho arredondado, em que só uma fica escolhida (o modelo de cada uma é <see cref="Theme.Choice"/>).</summary>
internal sealed class ChoicePanel : WrapPanel
{
    private static readonly Pen Outline = CreateOutline();

    public ChoicePanel() => HorizontalAlignment = HorizontalAlignment.Left;

    protected override void OnRender(DrawingContext dc)
    {
        // Meio pixel para dentro: a linha de 1 px sai nítida.
        if (ActualWidth > 1 && ActualHeight > 1)
            dc.DrawRoundedRectangle(Theme.Sunken, Outline, new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1), 9, 9);
    }

    private static Pen CreateOutline()
    {
        var pen = new Pen(Theme.Line, 1);
        pen.Freeze();
        return pen;
    }
}
