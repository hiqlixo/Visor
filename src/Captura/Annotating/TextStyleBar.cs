using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Captura.Editor;

namespace Captura.Annotating;

/// <summary>
/// Os botões de estilo do texto (Contorno, Etiqueta, Sombra, Simples), a fonte e o negrito, nas barras do editor e do
/// quadro (1.9.1). Cada janela tem os elementos no próprio XAML (com os estilos dela: <c>ToolButton</c> para os estilos);
/// este monta o conteúdo, mostra o estilo de um texto sem avisar (<see cref="Show"/>) e avisa quando a pessoa muda
/// (<see cref="Changed"/>).
/// </summary>
internal sealed class TextStyleBar
{
    private readonly Panel _looks;
    private readonly TextBlock _fontLabel;
    private readonly ToggleButton _bold;
    private bool _showing;

    public TextStyleBar(FrameworkElement resources, Panel looks, Button fontButton, TextBlock fontLabel, ToggleButton bold,
        TextLook look, string font, bool isBold)
    {
        _looks = looks;
        _fontLabel = fontLabel;
        _bold = bold;
        Look = look;
        Font = font;
        Bold = isBold;

        (TextLook Look, string Name)[] options =
        [
            (TextLook.Outline, "Contorno: legível em qualquer fundo"),
            (TextLook.Box, "Etiqueta: fundo na cor escolhida"),
            (TextLook.Shadow, "Sombra"),
            (TextLook.Plain, "Simples: só a letra"),
        ];
        foreach (var (option, name) in options)
        {
            var button = new RadioButton
            {
                GroupName = "Look",
                Style = (Style)resources.FindResource("ToolButton"),
                ToolTip = name,
                IsChecked = option == Look,
                Content = new Image { Source = LookIcon(option), Width = 26, Height = 22 },
                Tag = option,
            };
            button.Checked += (_, _) => Pick(look: option);
            looks.Children.Add(button);
        }

        var menu = Ui.Theme.Menu();
        foreach (var (name, label) in TextAnnotation.Fonts)
        {
            var item = new MenuItem { Header = new TextBlock { Text = label, FontFamily = new FontFamily(name), FontSize = 14 }, Tag = name };
            item.Click += (_, _) => Pick(font: name);
            menu.Items.Add(item);
        }
        menu.PlacementTarget = fontButton;
        menu.Placement = PlacementMode.Bottom;
        menu.Opened += (_, _) =>
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
                item.IsChecked = (string)item.Tag == Font;
        };
        fontButton.Click += (_, _) => menu.IsOpen = true;
        bold.IsChecked = Bold;
        bold.Checked += (_, _) => Pick(bold: true);
        bold.Unchecked += (_, _) => Pick(bold: false);
        ShowFont();
    }

    public TextLook Look { get; private set; }

    public string Font { get; private set; }

    public bool Bold { get; private set; }

    /// <summary>A pessoa escolheu outro estilo, fonte ou negrito (não avisa no <see cref="Show"/>).</summary>
    public event Action? Changed;

    /// <summary>Muda o estilo como se a pessoa tivesse escolhido (avisa <see cref="Changed"/>).</summary>
    public void Pick(TextLook? look = null, string? font = null, bool? bold = null)
    {
        Look = look ?? Look;
        Font = font ?? Font;
        Bold = bold ?? Bold;
        ShowFont();
        if (!_showing)
            Changed?.Invoke();
    }

    /// <summary>A barra passa a mostrar este estilo, sem avisar ninguém.</summary>
    public void Show(TextLook look, string font, bool bold)
    {
        _showing = true;
        try
        {
            foreach (var button in _looks.Children.OfType<RadioButton>())
                button.IsChecked = (TextLook)button.Tag == look;
            _bold.IsChecked = bold;
            Pick(look, font, bold);
        }
        finally
        {
            _showing = false;
        }
    }

    private void ShowFont()
    {
        _fontLabel.Text = Font;
        _fontLabel.FontFamily = new FontFamily(Font);
    }

    /// <summary>Um "A" desenhado no estilo, para o botão mostrar como fica.</summary>
    private static DrawingImage LookIcon(TextLook look)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 26, 22));
            new TextAnnotation(new Point(look == TextLook.Box ? 8 : 6, -1), "A", EditorPalette.Swatches[0], 17, look).Render(dc, null!);
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
