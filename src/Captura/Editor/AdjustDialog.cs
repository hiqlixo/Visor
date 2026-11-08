using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Captura.Infrastructure;

namespace Captura.Editor;

/// <summary>
/// "Ajustes": brilho, contraste, saturação e nitidez, mais automático, preto e branco e documento,
/// com prévia na própria imagem enquanto mexe. A prévia é calculada numa cópia reduzida (até
/// 4 MP), fora da thread da interface, uma de cada vez.
/// </summary>
internal sealed class AdjustDialog : DarkDialog
{
    private const long PreviewPixels = 4_000_000;

    private readonly ImagePixels _source;
    private readonly Action<BitmapSource?> _show;
    private readonly Slider _brightness;
    private readonly Slider _contrast;
    private readonly Slider _saturation;
    private readonly Slider _sharpness;
    private readonly ToggleButton _auto;
    private readonly ToggleButton _gray;
    private readonly ToggleButton _document;
    private readonly TextBlock _note;
    private readonly bool _autoChanges;
    private BitmapSource? _preview; // última prévia mostrada (null = imagem original)
    private bool _comparing;
    private bool _busy;
    private bool _pending;
    private bool _closed;
    private bool _resetting;

    private AdjustDialog(ImagePixels image, Action<BitmapSource?> show)
        : base("Ajustes")
    {
        var scale = Math.Sqrt(PreviewPixels / ((double)image.Width * image.Height));
        _source = scale < 1 ? image.Resize(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale))) : image;
        _show = show;
        _autoChanges = Adjustments.AutoChanges(_source);

        _auto = MakeToggle("Automático", "Estica os tons: o mais escuro vira preto e o mais claro, branco", Refresh);
        _gray = MakeToggle("Preto e branco", "Tira as cores", Refresh);
        _document = MakeToggle("Documento", "Foto de papel, receita ou anotação: fundo branco, texto escuro e sem sombra", Refresh);
        var toggles = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        foreach (var toggle in new[] { _auto, _gray, _document })
        {
            toggle.Margin = new Thickness(0, 0, 6, 6);
            toggles.Children.Add(toggle);
        }
        _note = new TextBlock { Foreground = Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6) };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        _brightness = AddSlider(grid, "Brilho", -100);
        _contrast = AddSlider(grid, "Contraste", -100);
        _saturation = AddSlider(grid, "Saturação", -100);
        _sharpness = AddSlider(grid, "Nitidez", 0);

        var reset = MakeButton("Redefinir", Reset, accent: false);
        // Segurar mostra a imagem original; soltar volta para a prévia.
        var compare = MakeButton("Comparar", () => { }, accent: false);
        compare.ToolTip = "Segure para ver a imagem como era";
        compare.Margin = new Thickness(6, 0, 0, 0);
        compare.PreviewMouseLeftButtonDown += (_, _) => Compare(true);
        compare.PreviewMouseLeftButtonUp += (_, _) => Compare(false);
        compare.MouseLeave += (_, _) => Compare(false);
        var apply = MakeButton("Aplicar", () => DialogResult = true, accent: true);
        apply.IsDefault = true;
        apply.Margin = new Thickness(0, 0, 8, 0);
        var cancel = MakeButton("Cancelar", () => DialogResult = false, accent: false);
        cancel.IsCancel = true;
        var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(reset, Dock.Left);
        DockPanel.SetDock(compare, Dock.Left);
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(apply, Dock.Right);
        buttons.Children.Add(reset);
        buttons.Children.Add(compare);
        buttons.Children.Add(cancel);
        buttons.Children.Add(apply);

        Content = new StackPanel
        {
            Margin = new Thickness(18, 16, 18, 16),
            Children =
            {
                toggles,
                _note,
                grid,
                new TextBlock { Text = "Duplo clique numa barra a volta para o zero. Ctrl+Z desfaz depois.", Foreground = Dim, FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0) },
                buttons,
            },
        };
        Closed += (_, _) => _closed = true;
    }

    /// <summary>Segurando "Comparar": a imagem original no lugar da prévia.</summary>
    private void Compare(bool original)
    {
        // Fechando com o botão segurado, o MouseLeave chega depois que o editor já tirou a prévia.
        if (_closed || _comparing == original)
            return;
        _comparing = original;
        _show(original ? null : _preview);
    }

    public Adjustments Settings => new(
        (int)_brightness.Value,
        (int)_contrast.Value,
        (int)_saturation.Value,
        (int)_sharpness.Value,
        _auto.IsChecked == true,
        _gray.IsChecked == true,
        _document.IsChecked == true);

    /// <summary>
    /// Pergunta os ajustes, mostrando a prévia por <paramref name="show"/> (null = imagem original).
    /// Retorna null se cancelou. A janela fica no canto de cima à direita do editor, para não tapar a imagem.
    /// </summary>
    public static Adjustments? Ask(Window owner, ImagePixels image, Action<BitmapSource?> show)
    {
        var dialog = new AdjustDialog(image, show) { Owner = owner, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Loaded += (_, _) =>
        {
            if (owner.Content is FrameworkElement content && PresentationSource.FromVisual(content)?.CompositionTarget is { } target)
            {
                var corner = target.TransformFromDevice.Transform(content.PointToScreen(new Point(content.ActualWidth, 0)));
                dialog.Left = corner.X - dialog.ActualWidth - 24;
                dialog.Top = corner.Y + 60;
            }
        };
        return dialog.ShowDialog() == true ? dialog.Settings : null;
    }

    /// <summary>Só para os testes desenharem a janela fora da tela.</summary>
    internal static AdjustDialog CreateForPreview(ImagePixels image) => new(image, _ => { });

    private Slider AddSlider(Grid grid, string label, int minimum)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        var value = new TextBlock { Text = "0", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
        var slider = new Slider
        {
            Minimum = minimum,
            Maximum = 100,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            SmallChange = 1,
            LargeChange = 10,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Duplo clique volta para o zero",
        };
        slider.ValueChanged += (_, e) =>
        {
            value.Text = e.NewValue > 0 && minimum < 0 ? $"+{e.NewValue:0}" : $"{e.NewValue:0}";
            Refresh();
        };
        slider.MouseDoubleClick += (_, _) => slider.Value = 0;
        Grid.SetRow(name, row);
        Grid.SetRow(slider, row);
        Grid.SetColumn(slider, 1);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 2);
        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(value);
        return slider;
    }

    private void Reset()
    {
        _resetting = true;
        foreach (var slider in new[] { _brightness, _contrast, _saturation, _sharpness })
            slider.Value = 0;
        foreach (var toggle in new[] { _auto, _gray, _document })
            toggle.IsChecked = false;
        _resetting = false;
        Refresh();
    }

    /// <summary>Recalcula a prévia; se uma já está sendo calculada, espera ela acabar e calcula a mais recente.</summary>
    private void Refresh()
    {
        if (_resetting)
            return;
        UpdateNote();
        if (_busy)
        {
            _pending = true;
            return;
        }
        _busy = true;
        _pending = false;
        var settings = Settings;
        var source = _source;
        Task.Run(() => settings.IsNeutral ? null : settings.Apply(source).Bitmap).ContinueWith(task => Dispatcher.BeginInvoke(() =>
        {
            _busy = false;
            if (_closed)
                return;
            if (task.Exception is null)
            {
                _preview = task.Result;
                if (!_comparing)
                    _show(_preview);
            }
            else
            {
                Log.Error("Falha na prévia dos ajustes", task.Exception);
            }
            if (_pending)
                Refresh();
        }), TaskScheduler.Default);
    }

    /// <summary>Explica quando o "Automático" ligado não muda nada (prints já vão do preto ao branco).</summary>
    private void UpdateNote()
    {
        var useless = _auto.IsChecked == true && _document.IsChecked != true && !_autoChanges;
        _note.Text = "Esta imagem já vai do preto ao branco: o automático não tem o que corrigir. Use brilho e contraste.";
        _note.Visibility = useless ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Os testes mexem nos controles por aqui (como a pessoa faria com o mouse).</summary>
    internal void Set(Adjustments settings)
    {
        _resetting = true;
        _brightness.Value = settings.Brightness;
        _contrast.Value = settings.Contrast;
        _saturation.Value = settings.Saturation;
        _sharpness.Value = settings.Sharpness;
        _auto.IsChecked = settings.Auto;
        _gray.IsChecked = settings.Gray;
        _document.IsChecked = settings.Document;
        _resetting = false;
        Refresh();
    }

    internal bool NoteVisible => _note.Visibility == Visibility.Visible;

    /// <summary>Para os testes: abre sem ser modal, com a prévia indo para <paramref name="show"/>.</summary>
    internal static AdjustDialog CreateLive(ImagePixels image, Action<BitmapSource?> show) => new(image, show);
}
