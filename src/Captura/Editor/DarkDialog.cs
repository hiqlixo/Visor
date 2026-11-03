using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Captura.Native;

namespace Captura.Editor;

/// <summary>Base das janelinhas do editor (redimensionar, ajustes): fundo e barra de título escuros, botões arredondados.</summary>
internal abstract class DarkDialog : Window
{
    // Um por thread: o modelo pertence à thread que o criou (os testes abrem janelas em várias).
    [ThreadStatic]
    private static ControlTemplate? _buttonTemplate;

    private static ControlTemplate ButtonTemplate => _buttonTemplate ??= Ui.Theme.Parse<ControlTemplate>("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ButtonBase">
            <Border Name="Box" Background="{TemplateBinding Background}" CornerRadius="5" Padding="12,5">
                <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
            </Border>
            <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="Box" Property="Opacity" Value="0.85" />
                </Trigger>
                <Trigger Property="IsEnabled" Value="False">
                    <Setter TargetName="Box" Property="Opacity" Value="0.4" />
                </Trigger>
            </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    protected static readonly Brush Accent = Frozen(new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)));
    protected static readonly Brush Plain = Frozen(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)));

    protected DarkDialog(string title)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x26));
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        // Dicas, barras de rolagem, controles deslizantes e menus escuros.
        Ui.Theme.Use(this);
        SourceInitialized += (_, _) =>
        {
            var enabled = 1;
            NativeMethods.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, NativeMethods.DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
        };
    }

    protected static Brush Dim { get; } = Frozen(new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)));

    protected static Button MakeButton(string text, Action click, bool accent)
    {
        var button = new Button { Content = text };
        Paint(button, accent ? Accent : Plain);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Botão que fica ligado ou desligado (azul quando ligado).</summary>
    protected static System.Windows.Controls.Primitives.ToggleButton MakeToggle(string text, string tooltip, Action changed)
    {
        var toggle = new System.Windows.Controls.Primitives.ToggleButton { Content = text, ToolTip = tooltip };
        Paint(toggle, Plain);
        toggle.Checked += (_, _) =>
        {
            toggle.Background = Accent;
            changed();
        };
        toggle.Unchecked += (_, _) =>
        {
            toggle.Background = Plain;
            changed();
        };
        return toggle;
    }

    /// <summary>Botões em fila em que só um fica ligado por vez (como abas). <paramref name="changed"/> recebe a posição escolhida.</summary>
    protected static WrapPanel MakeChoice(string[] labels, int selected, Action<int> changed, string?[]? tooltips = null)
    {
        var panel = new WrapPanel();
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            var option = new RadioButton { Content = labels[i], ToolTip = tooltips?[i], Margin = new Thickness(0, 0, 6, 6), IsChecked = i == selected };
            Paint(option, i == selected ? Accent : Plain);
            option.Checked += (_, _) =>
            {
                option.Background = Accent;
                changed(index);
            };
            option.Unchecked += (_, _) => option.Background = Plain;
            panel.Children.Add(option);
        }
        return panel;
    }

    private static void Paint(System.Windows.Controls.Primitives.ButtonBase button, Brush background)
    {
        button.Template = ButtonTemplate;
        button.Foreground = Brushes.White;
        button.Background = background;
        button.Cursor = System.Windows.Input.Cursors.Hand;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
