using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Captura.Editor;

/// <summary>"Redimensionar": largura e altura em pixels, com a proporção travada por padrão.</summary>
internal sealed class ResizeDialog : DarkDialog
{
    /// <summary>O maior lado aceito; capturas com rolagem chegam a 30.000 px (o limite de 150 megapixels vale depois).</summary>
    public const int MaxSide = 60000;

    private readonly int _width;
    private readonly int _height;
    private readonly TextBox _widthBox;
    private readonly TextBox _heightBox;
    private readonly CheckBox _keepRatio;
    private readonly Button _ok;
    private bool _syncing;

    private ResizeDialog(int width, int height)
        : base("Redimensionar")
    {
        _width = width;
        _height = height;

        _widthBox = Field(width);
        _heightBox = Field(height);
        _keepRatio = new CheckBox { Content = "Manter a proporção", IsChecked = true, Foreground = Brushes.White, Margin = new Thickness(0, 10, 0, 0) };
        _ok = MakeButton("Redimensionar", Accept, accent: true);
        _ok.IsDefault = true;
        var cancel = MakeButton("Cancelar", () => DialogResult = false, accent: false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(8, 0, 0, 0);

        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        presets.Children.Add(new TextBlock { Text = "Rápido:", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach (var percent in new[] { 25, 50, 75 })
        {
            var preset = MakeButton($"{percent}%", () => SetSize(Scale(width, percent), Scale(height, percent)), accent: false);
            preset.Margin = new Thickness(0, 0, 6, 0);
            presets.Children.Add(preset);
        }

        var grid = new Grid { Margin = new Thickness(18, 14, 18, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AddRow(grid, 0, "Largura", _widthBox);
        AddRow(grid, 1, "Altura", _heightBox);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);

        Content = new StackPanel
        {
            Margin = new Thickness(0, 0, 0, 16),
            Children =
            {
                new TextBlock { Text = $"Tamanho atual: {width} × {height} px", Foreground = Dim, Margin = new Thickness(18, 16, 18, 0) },
                grid,
                new StackPanel { Margin = new Thickness(18, 0, 18, 0), Children = { _keepRatio, presets, buttons } },
            },
        };

        _widthBox.TextChanged += (_, _) => Sync(fromWidth: true);
        _heightBox.TextChanged += (_, _) => Sync(fromWidth: false);
        _keepRatio.Checked += (_, _) => Sync(fromWidth: true);
        Loaded += (_, _) =>
        {
            _widthBox.Focus();
            _widthBox.SelectAll();
        };
        Sync(fromWidth: true); // uma imagem maior que o limite abre com o botão apagado
    }

    public (int Width, int Height)? Result { get; private set; }

    /// <summary>Pergunta o novo tamanho; null se cancelou.</summary>
    public static (int Width, int Height)? Ask(Window owner, int width, int height)
    {
        var dialog = new ResizeDialog(width, height) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    /// <summary>Só para os testes desenharem a janela fora da tela.</summary>
    internal static ResizeDialog CreateForPreview(int width, int height) => new(width, height);

    /// <summary>
    /// O outro lado, na mesma proporção: <paramref name="value"/> × <paramref name="to"/> / <paramref name="from"/>.
    /// Sem cortar no limite: cortado, a imagem sairia achatada; acima dele, o botão só fica apagado.
    /// </summary>
    internal static int Proportional(int value, int from, int to) => (int)Math.Clamp(Math.Round(value * (double)to / from), 1, int.MaxValue);

    private static int Scale(int side, int percent) => Math.Max(1, (int)Math.Round(side * percent / 100.0));

    private void SetSize(int width, int height)
    {
        _syncing = true;
        _widthBox.Text = width.ToString();
        _heightBox.Text = height.ToString();
        _syncing = false;
        Sync(fromWidth: true);
    }

    private void Sync(bool fromWidth)
    {
        if (_syncing)
            return;
        if (_keepRatio.IsChecked == true && Parse(fromWidth ? _widthBox : _heightBox) is int value)
        {
            _syncing = true;
            if (fromWidth)
                _heightBox.Text = Proportional(value, _width, _height).ToString();
            else
                _widthBox.Text = Proportional(value, _height, _width).ToString();
            _syncing = false;
        }
        _ok.IsEnabled = Parse(_widthBox) is not null && Parse(_heightBox) is not null;
    }

    private static int? Parse(TextBox box) =>
        int.TryParse(box.Text.Trim(), out var value) && value is >= 1 and <= MaxSide ? value : null;

    private void Accept()
    {
        if (Parse(_widthBox) is int width && Parse(_heightBox) is int height)
        {
            Result = (width, height);
            DialogResult = true;
        }
    }

    private static TextBox Field(int value) => new()
    {
        Text = value.ToString(),
        Width = 96,
        Padding = new Thickness(4, 3, 4, 3),
        Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1B)),
        Foreground = Brushes.White,
        CaretBrush = Brushes.White,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)),
        Margin = new Thickness(0, 4, 0, 4),
    };

    private static void AddRow(Grid grid, int row, string label, TextBox box)
    {
        grid.RowDefinitions.Add(new RowDefinition());
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var unit = new TextBlock { Text = "px", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetRow(name, row);
        Grid.SetRow(box, row);
        Grid.SetColumn(box, 1);
        Grid.SetRow(unit, row);
        Grid.SetColumn(unit, 2);
        grid.Children.Add(name);
        grid.Children.Add(box);
        grid.Children.Add(unit);
    }
}
