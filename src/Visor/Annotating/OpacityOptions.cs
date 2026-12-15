using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Visor.Editor;

namespace Visor.Annotating;

/// <summary>
/// A opacidade das imagens coladas (2.6.0, do Shottr: "sobrepor imagens, semitransparentes"): quatro botões, opaca,
/// 75%, 50% e 25%, nas barras do editor e do quadro, que aparecem com imagens selecionadas. Cada janela tem o painel no
/// próprio XAML; este monta os botões, mostra a opacidade das selecionadas sem avisar (<see cref="Show"/>) e avisa
/// quando a pessoa escolhe (<see cref="Picked"/>).
/// </summary>
internal sealed class OpacityOptions
{
    private readonly List<(RadioButton Button, double Opacity)> _buttons = [];
    private bool _showing;

    public OpacityOptions(FrameworkElement resources, Panel panel)
    {
        panel.Children.Add(new TextBlock
        {
            Text = "Opacidade",
            Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 4, 0),
        });
        foreach (var opacity in ImageAnnotation.Opacities)
        {
            var button = new RadioButton
            {
                GroupName = "ImageOpacity",
                Style = (Style)resources.FindResource("ToolButton"),
                ToolTip = opacity >= 1 ? "Imagem opaca" : $"Imagem a {opacity:P0}: o que está embaixo aparece",
                Content = Icon(opacity),
                IsChecked = opacity >= 1,
            };
            var value = opacity;
            button.Checked += (_, _) =>
            {
                if (!_showing)
                    Picked?.Invoke(value);
            };
            panel.Children.Add(button);
            _buttons.Add((button, opacity));
        }
    }

    /// <summary>A pessoa escolheu uma opacidade (não avisa no <see cref="Show"/>).</summary>
    public event Action<double>? Picked;

    /// <summary>Marca o botão desta opacidade (null ou uma que não está na barra: nenhum), sem avisar.</summary>
    public void Show(double? opacity)
    {
        _showing = true;
        try
        {
            foreach (var (button, value) in _buttons)
                button.IsChecked = opacity is double o && Math.Abs(o - value) < 0.01;
        }
        finally
        {
            _showing = false;
        }
    }

    /// <summary>A opacidade comum às imagens; null se não são todas imagens ou se diferem.</summary>
    public static double? CommonOf(IReadOnlyList<Annotation> items)
    {
        if (items.Count == 0 || items[0] is not ImageAnnotation first)
            return null;
        return items.All(a => a is ImageAnnotation image && Math.Abs(image.Opacity - first.Opacity) < 0.01) ? first.Opacity : null;
    }

    /// <summary>Uma folha branca na opacidade, sobre um traço escuro (para ver o quanto transparece).</summary>
    private static UIElement Icon(double opacity)
    {
        var grid = new Grid { Width = 20, Height = 20 };
        grid.Children.Add(new Line { X1 = 3, Y1 = 17, X2 = 17, Y2 = 3, Stroke = Brushes.White, StrokeThickness = 1.4, Opacity = 0.55 });
        grid.Children.Add(new Rectangle
        {
            Width = 13,
            Height = 13,
            RadiusX = 2,
            RadiusY = 2,
            Fill = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * opacity), 0xFF, 0xFF, 0xFF)),
            Stroke = Brushes.White,
            StrokeThickness = 1.2,
        });
        return grid;
    }
}
