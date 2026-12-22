using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Visor.Infrastructure;
using Visor.Native;

namespace Visor.Recording;

/// <summary>Painel flutuante da gravação: ponto vermelho, tempo, tamanho do arquivo e os botões (o do som só no vídeo com som). Fica fora da gravação.</summary>
internal sealed class RecordingPanel : Window
{
    private static readonly Brush ButtonBackground = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Red = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));
    private static readonly Brush Amber = Frozen(Color.FromRgb(0xF5, 0x9E, 0x0B));
    private readonly Border _dot;
    private readonly TextBlock _time;
    private readonly TextBlock _size;
    private readonly TextBlock _pauseLabel;
    private readonly StackPanel _buttons;
    private readonly TextBlock _soundIcon;
    private readonly Border _soundButton;
    private readonly string _format;

    public RecordingPanel(string format, bool sound = false)
    {
        _format = format;
        Title = $"{AppInfo.Name} - gravação";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;

        _dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Red, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        _dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        _time = new TextBlock { Text = "0:00", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold, MinWidth = 48, VerticalAlignment = VerticalAlignment.Center };
        _size = new TextBlock { Text = format, Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), MinWidth = 96, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        _pauseLabel = new TextBlock { Text = "Pausar", Foreground = Brushes.White };
        var stop = MakeButton(new TextBlock { Text = "Parar", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold }, () => StopRequested?.Invoke());
        stop.Background = Red;
        stop.ToolTip = "Para e salva (ou aperte o atalho da gravação de novo)";
        _soundIcon = new TextBlock { Foreground = Brushes.White, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 };
        _soundButton = MakeButton(_soundIcon, () => SoundRequested?.Invoke());
        SetMuted(false);
        _buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (sound)
            _buttons.Children.Add(_soundButton);
        _buttons.Children.Add(MakeButton(_pauseLabel, () => PauseRequested?.Invoke()));
        _buttons.Children.Add(stop);
        _buttons.Children.Add(MakeButton(new TextBlock { Text = "Cancelar", Foreground = Brushes.White }, () => CancelRequested?.Invoke()));

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(_time);
        row.Children.Add(_size);
        row.Children.Add(_buttons);
        Content = new Border
        {
            Margin = new Thickness(10),
            Padding = new Thickness(14, 8, 8, 8),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x1F, 0x1F, 0x1F)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Direction = 270, Opacity = 0.5 },
            Child = row,
        };
        // Clicar nos botões não tira o foco do programa que está sendo gravado, e o painel não sai na gravação.
        SourceInitialized += (_, _) => NativeWindow.MakeFloating(new WindowInteropHelper(this).Handle);
    }

    public event Action? StopRequested;

    public event Action? CancelRequested;

    public event Action? PauseRequested;

    public event Action? SoundRequested;

    /// <summary>O botão do som, para os testes; sem som na gravação, ele não está no painel.</summary>
    internal bool ShowsSound => _buttons.Children.Contains(_soundButton);

    public void SetMuted(bool muted)
    {
        _soundIcon.Text = muted ? "\uE74F" : "\uE767";
        _soundButton.Opacity = muted ? 0.6 : 1;
        _soundButton.ToolTip = muted ? "Sem som (clique para voltar a gravar o som)" : "Gravando com som (clique para tirar)";
    }

    public void Update(TimeSpan elapsed, long bytes)
    {
        _time.Text = Format(elapsed);
        _size.Text = bytes > 0 ? $"{_format} · {Size(bytes)}" : _format;
    }

    public void SetPaused(bool paused)
    {
        _pauseLabel.Text = paused ? "Continuar" : "Pausar";
        _dot.Background = paused ? Amber : Red;
    }

    public void ShowSaving(bool save)
    {
        _dot.BeginAnimation(OpacityProperty, null);
        _buttons.IsEnabled = false;
        _buttons.Opacity = 0.4;
        _size.Text = save ? "Salvando…" : "Cancelando…";
    }

    /// <summary>"0:07", "12:34", "1:02:03".</summary>
    internal static string Format(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    /// <summary>"340 KB", "4,2 MB" (vírgula do português, como o resto do app).</summary>
    internal static string Size(long bytes) => bytes < 1024 * 1024
        ? $"{Math.Max(1, bytes / 1024)} KB"
        : (bytes / 1024.0 / 1024).ToString(bytes < 100L * 1024 * 1024 ? "0.0" : "0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " MB";

    private static Border MakeButton(TextBlock label, Action action)
    {
        var button = new Border
        {
            Background = ButtonBackground,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(4, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Child = label,
        };
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        return button;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
