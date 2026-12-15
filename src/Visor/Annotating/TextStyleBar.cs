using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Editor;

namespace Visor.Annotating;

/// <summary>
/// Os botões de estilo do texto (Contorno, Etiqueta, Sombra, Simples), a fonte e o negrito, nas barras do editor e do
/// quadro (1.9.1). Cada janela tem os elementos no próprio XAML (com os estilos dela: <c>ToolButton</c> para os estilos);
/// este monta o conteúdo, mostra o estilo de um texto sem avisar (<see cref="Show"/>) e avisa quando a pessoa muda
/// (<see cref="Changed"/>).
/// <para>
/// Desde a 2.6.0, também o tamanho da letra (pedido "adicionar tamanho da fonte"): um campo onde se digita o número
/// (pixels da imagem no editor, unidades do quadro no quadro), a lista de tamanhos comuns e os botões − e +, que andam
/// pela lista (<see cref="Presets"/>), como o Ctrl+Shift+&lt; e &gt; do Word. O tamanho avisa à parte
/// (<see cref="SizePicked"/>): mudar o estilo de vários textos não iguala o tamanho deles.
/// </para>
/// </summary>
internal sealed class TextStyleBar
{
    private readonly Panel _looks;
    private readonly TextBlock _fontLabel;
    private readonly ToggleButton _bold;
    private readonly TextBox _sizeBox;
    private bool _showing;

    /// <summary>Os tamanhos da lista e dos passos de − e + (os três da barra de espessura, 18, 26 e 38, estão nela).</summary>
    public static readonly double[] Presets = [8, 10, 12, 14, 16, 18, 20, 24, 26, 32, 38, 48, 56, 64, 72, 96, 128, 160, 200, 256];

    public const double MinSize = 4;

    public const double MaxSize = 999;

    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    public TextStyleBar(FrameworkElement resources, Panel looks, Button fontButton, TextBlock fontLabel, ToggleButton bold,
        Panel sizePanel, TextLook look, string font, bool isBold, double size)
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

        Size = Math.Clamp(size, MinSize, MaxSize);
        _sizeBox = BuildSize(resources, sizePanel);
        ShowSize(Size);
    }

    public TextLook Look { get; private set; }

    public string Font { get; private set; }

    public bool Bold { get; private set; }

    /// <summary>Os testes entregam teclas sem o teclado de verdade: aqui dizem quais modificadores estariam apertados.</summary>
    internal static ModifierKeys? ModifiersOverride { get; set; }

    /// <summary>Ctrl, Shift e Alt apertados agora (ou os dos testes).</summary>
    internal static ModifierKeys Modifiers => ModifiersOverride ?? Keyboard.Modifiers;

    /// <summary>O campo do tamanho (para os testes digitarem nele).</summary>
    internal TextBox SizeBox => _sizeBox;

    /// <summary>O tamanho da letra dos próximos textos (o último escolhido ou mostrado).</summary>
    public double Size { get; private set; }

    /// <summary>A pessoa escolheu outro estilo, fonte ou negrito (não avisa no <see cref="Show"/>).</summary>
    public event Action? Changed;

    /// <summary>A pessoa escolheu outro tamanho de letra (não avisa no <see cref="ShowSize"/>).</summary>
    public event Action<double>? SizePicked;

    /// <summary>
    /// O campo do tamanho perdeu o foco ou terminou com Enter ou Esc (o elemento que ficou com o foco, null no Enter e no Esc):
    /// a janela devolve o foco à caixa de digitação ou à área de desenho.
    /// </summary>
    public event Action<IInputElement?>? SizeFieldLeft;

    /// <summary>O elemento é o campo do tamanho (as teclas dele não são atalhos da janela).</summary>
    public bool Owns(object? element) => ReferenceEquals(element, _sizeBox) || (element is DependencyObject d && _sizeBox.IsAncestorOf(d));

    /// <summary>Muda o tamanho como se a pessoa tivesse escolhido (avisa <see cref="SizePicked"/>).</summary>
    public void PickSize(double size)
    {
        Size = Math.Clamp(Math.Round(size, 1), MinSize, MaxSize);
        _sizeBox.Text = Describe(Size);
        SizePicked?.Invoke(Size);
    }

    /// <summary>O próximo tamanho da lista para cima (+1) ou para baixo (-1), a partir do mostrado.</summary>
    public void StepSize(int direction) => PickSize(Step(Size, direction));

    /// <summary>A barra passa a mostrar este tamanho, sem avisar (null: textos de tamanhos diferentes, o campo fica vazio).</summary>
    public void ShowSize(double? size)
    {
        if (size is double value)
            Size = Math.Clamp(Math.Round(value, 1), MinSize, MaxSize);
        _sizeBox.Text = size is null ? "" : Describe(Size);
    }

    /// <summary>Ctrl+Shift+&gt; aumenta e Ctrl+Shift+&lt; diminui a letra (como no Word); false para as outras teclas.</summary>
    public bool HandleKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers != (ModifierKeys.Control | ModifierKeys.Shift) || key is not (Key.OemPeriod or Key.OemComma))
            return false;
        StepSize(key == Key.OemPeriod ? 1 : -1);
        return true;
    }

    /// <summary>O tamanho seguinte da lista: o primeiro maior (ou menor) que o atual; nas pontas, para nos limites.</summary>
    public static double Step(double size, int direction)
    {
        if (direction > 0)
            return Presets.FirstOrDefault(p => p > size + 0.05, Math.Min(MaxSize, Math.Max(size, Presets[^1])));
        return Presets.LastOrDefault(p => p < size - 0.05, Math.Max(MinSize, Math.Min(size, Presets[0])));
    }

    /// <summary>"26", "26,5": até uma casa (o tamanho é guardado com uma casa; um canto puxado dá 31,7).</summary>
    public static string Describe(double size) => size.ToString("0.#", Portuguese);

    /// <summary>"26", "26,5", "26.5", "26 px" → o número (dentro dos limites); null se não é um número.</summary>
    public static double? ParseSize(string text)
    {
        var clean = text.Trim().Replace("px", "", StringComparison.OrdinalIgnoreCase).Trim().Replace(',', '.');
        if (!double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || value <= 0)
            return null;
        return Math.Clamp(Math.Round(value, 1), MinSize, MaxSize);
    }

    private TextBox BuildSize(FrameworkElement resources, Panel panel)
    {
        var box = new TextBox
        {
            Style = Ui.Theme.Field,
            Width = 46,
            Padding = new Thickness(2, 3, 2, 3),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            ToolTip = "Tamanho da letra: digite e aperte Enter, ou use a roda (Ctrl+Shift+> e Ctrl+Shift+<)",
        };
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // O primeiro clique seleciona o número inteiro (para digitar por cima), como nos campos de tamanho dos editores de texto.
            if (!box.IsKeyboardFocusWithin)
            {
                box.Focus();
                e.Handled = true;
            }
        };
        box.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Enter:
                    ApplyField();
                    e.Handled = true;
                    SizeFieldLeft?.Invoke(null);
                    break;
                case Key.Escape:
                    _sizeBox.Text = Describe(Size);
                    e.Handled = true;
                    SizeFieldLeft?.Invoke(null);
                    break;
                case Key.Up or Key.Down:
                    // Setas: de 1 em 1 (a roda e os botões andam pela lista).
                    PickSize((ParseSize(box.Text) ?? Size) + (e.Key == Key.Up ? 1 : -1));
                    box.SelectAll();
                    e.Handled = true;
                    break;
                default:
                    if (HandleKey(e.Key, Modifiers))
                    {
                        box.SelectAll();
                        e.Handled = true;
                    }
                    break;
            }
        };
        box.LostKeyboardFocus += (_, e) =>
        {
            if (!ReferenceEquals(e.NewFocus, box))
            {
                ApplyField();
                SizeFieldLeft?.Invoke(e.NewFocus);
            }
        };
        box.PreviewMouseWheel += (_, e) =>
        {
            StepSize(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
        };

        var menu = Ui.Theme.Menu();
        foreach (var preset in Presets)
        {
            var item = new MenuItem { Header = Describe(preset), Tag = preset };
            item.Click += (_, _) => PickSize((double)item.Tag);
            menu.Items.Add(item);
        }
        var list = Button(resources, "\uE70D", "Tamanhos comuns", 9);
        menu.PlacementTarget = box;
        menu.Placement = PlacementMode.Bottom;
        menu.Opened += (_, _) =>
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
                item.IsChecked = Math.Abs((double)item.Tag - Size) < 0.05;
        };
        list.Click += (_, _) => menu.IsOpen = true;

        var smaller = Button(resources, "\uE738", "Letra menor (Ctrl+Shift+<)", 12);
        smaller.Click += (_, _) => StepSize(-1);
        var bigger = Button(resources, "\uE710", "Letra maior (Ctrl+Shift+>)", 12);
        bigger.Click += (_, _) => StepSize(1);

        panel.Children.Add(box);
        panel.Children.Add(list);
        panel.Children.Add(smaller);
        panel.Children.Add(bigger);
        return box;
    }

    /// <summary>O número digitado vale; se não é um número, volta o de antes.</summary>
    private void ApplyField()
    {
        if (ParseSize(_sizeBox.Text) is double size)
        {
            if (Math.Abs(size - Size) > 0.01 || _sizeBox.Text != Describe(size))
                PickSize(size);
        }
        else if (_sizeBox.Text.Trim().Length > 0)
        {
            _sizeBox.Text = Describe(Size);
        }
    }

    private static Button Button(FrameworkElement resources, string glyph, string tip, double glyphSize) => new()
    {
        Style = (Style)resources.FindResource("ActionButton"),
        ToolTip = tip,
        Content = new TextBlock { Style = (Style)resources.FindResource("Glyph"), FontSize = glyphSize, Text = glyph },
    };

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
