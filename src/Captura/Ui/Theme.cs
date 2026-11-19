using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Native;

namespace Captura.Ui;

/// <summary>
/// Aparência escura comum às janelas do app: menus de clique direito, dicas, barras de rolagem,
/// controles deslizantes e chaves liga/desliga no estilo do Windows 11. Os estilos são lidos
/// de XAML uma vez por thread (cada um pertence à thread que o criou, e os testes abrem janelas
/// em várias).
/// </summary>
internal static class Theme
{
    public static readonly Color AccentColor = Color.FromRgb(0x3B, 0x82, 0xF6);

    public static Brush Accent { get; } = Frozen(AccentColor);

    /// <summary>Fundo das janelas.</summary>
    public static Brush Window { get; } = Frozen(Color.FromRgb(0x20, 0x20, 0x20));

    /// <summary>Barras e cartões.</summary>
    public static Brush Card { get; } = Frozen(Color.FromRgb(0x2B, 0x2B, 0x2B));

    public static Brush Line { get; } = Frozen(Color.FromRgb(0x3A, 0x3A, 0x3A));

    public static Brush Dim { get; } = Frozen(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));

    public static Brush Faint { get; } = Frozen(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));

    public static Brush Warning { get; } = Frozen(Color.FromRgb(0xFB, 0xBF, 0x24));

    [ThreadStatic]
    private static ResourceDictionary? _resources;

    public static ResourceDictionary Resources => _resources ??= Parse<ResourceDictionary>(Xaml);

    private static readonly object XamlLock = new();

    /// <summary>
    /// Lê XAML, uma thread por vez: o leitor do WPF guarda um cache interno que quebra quando duas
    /// threads leem ao mesmo tempo (os testes abrem janelas em várias threads).
    /// </summary>
    public static T Parse<T>(string xaml)
    {
        lock (XamlLock)
            return (T)XamlReader.Parse(xaml);
    }

    /// <summary>Chave liga/desliga (para um ToggleButton).</summary>
    public static Style Switch => (Style)Resources["Switch"];

    /// <summary>Caixa de texto escura.</summary>
    public static Style Field => (Style)Resources["Field"];

    /// <summary>Põe os estilos escuros em <paramref name="element"/> e em tudo dentro dele.</summary>
    public static void Use(FrameworkElement element) => element.Resources.MergedDictionaries.Add(Resources);

    /// <summary>Menu de clique direito escuro (os estilos vão no próprio menu, que abre fora da janela).</summary>
    public static System.Windows.Controls.ContextMenu Menu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        menu.Resources.MergedDictionaries.Add(Resources);
        menu.Style = (Style)Resources[typeof(System.Windows.Controls.ContextMenu)];
        return menu;
    }

    /// <summary>Barra de título escura e, com <paramref name="caption"/>, da mesma cor da barra de ferramentas.</summary>
    public static void DarkTitleBar(Window window, Color? caption = null)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var enabled = 1;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
        if (caption is { } color)
        {
            // COLORREF: 0x00BBGGRR. Antes do Windows 11 o atributo não existe e a chamada só falha.
            var colorRef = color.R | color.G << 8 | color.B << 16;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DwmwaCaptionColor, ref colorRef, sizeof(int));
        }
    }

    /// <summary>Cantos arredondados do Windows 11 numa janela sem borda (menus, painéis flutuantes).</summary>
    public static void RoundCorners(IntPtr hwnd, bool small = false)
    {
        var preference = small ? 3 : 2; // DWMWCP_ROUNDSMALL : DWMWCP_ROUND
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    /// <summary>O ícone do app (o mesmo do .exe), para as janelas.</summary>
    public static BitmapFrame AppIcon()
    {
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream("Captura.ico")!;
        return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private const string Xaml = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <!-- O canto entre as duas barras de rolagem usa esta cor do sistema (clara por padrão). -->
            <SolidColorBrush x:Key="{x:Static SystemColors.ControlBrushKey}" Color="#FF161616" />

            <Style TargetType="ToolTip">
                <Setter Property="Foreground" Value="White" />
                <Setter Property="FontFamily" Value="Segoe UI" />
                <Setter Property="FontSize" Value="12" />
                <Setter Property="HasDropShadow" Value="False" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ToolTip">
                            <Border Background="#FF2B2B2B" BorderBrush="#FF454545" BorderThickness="1" CornerRadius="6"
                                    Padding="9,6" Margin="0,0,8,8" MaxWidth="420">
                                <Border.Effect>
                                    <DropShadowEffect BlurRadius="10" ShadowDepth="2" Direction="270" Opacity="0.45" />
                                </Border.Effect>
                                <ContentPresenter>
                                    <ContentPresenter.Resources>
                                        <Style TargetType="TextBlock">
                                            <Setter Property="TextWrapping" Value="Wrap" />
                                        </Style>
                                    </ContentPresenter.Resources>
                                </ContentPresenter>
                            </Border>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style TargetType="ContextMenu">
                <Setter Property="Foreground" Value="White" />
                <Setter Property="FontFamily" Value="Segoe UI" />
                <Setter Property="FontSize" Value="12.5" />
                <Setter Property="HasDropShadow" Value="True" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ContextMenu">
                            <Border Background="#FF2B2B2B" BorderBrush="#FF404040" BorderThickness="1" CornerRadius="8"
                                    Padding="4" Margin="0,0,10,10" MinWidth="200">
                                <Border.Effect>
                                    <DropShadowEffect BlurRadius="14" ShadowDepth="3" Direction="270" Opacity="0.5" />
                                </Border.Effect>
                                <ItemsPresenter />
                            </Border>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style TargetType="MenuItem">
                <Setter Property="Foreground" Value="White" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="MenuItem">
                            <Border x:Name="Box" Background="Transparent" CornerRadius="5" Padding="8,6,10,6">
                                <Grid>
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="28" />
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="Auto" />
                                    </Grid.ColumnDefinitions>
                                    <ContentPresenter ContentSource="Icon" VerticalAlignment="Center" HorizontalAlignment="Left" />
                                    <TextBlock x:Name="Check" Text="&#xE73E;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets"
                                               FontSize="12" VerticalAlignment="Center" Visibility="Collapsed" />
                                    <ContentPresenter Grid.Column="1" ContentSource="Header" RecognizesAccessKey="True"
                                                      VerticalAlignment="Center" Margin="0,0,28,0" />
                                    <TextBlock Grid.Column="2" Text="{TemplateBinding InputGestureText}" Foreground="#8CFFFFFF"
                                               VerticalAlignment="Center" />
                                </Grid>
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsHighlighted" Value="True">
                                    <Setter TargetName="Box" Property="Background" Value="#FF3A3A3A" />
                                </Trigger>
                                <Trigger Property="IsChecked" Value="True">
                                    <Setter TargetName="Check" Property="Visibility" Value="Visible" />
                                </Trigger>
                                <Trigger Property="IsEnabled" Value="False">
                                    <Setter Property="Opacity" Value="0.4" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="Separator">
                            <Border Height="1" Background="#FF3A3A3A" Margin="6,4" />
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="ScrollPage" TargetType="RepeatButton">
                <Setter Property="Focusable" Value="False" />
                <Setter Property="IsTabStop" Value="False" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="RepeatButton">
                            <Border Background="Transparent" />
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="ScrollThumb" TargetType="Thumb">
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="Thumb">
                            <Border x:Name="Bar" Background="#55FFFFFF" CornerRadius="3" Margin="2" />
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Bar" Property="Background" Value="#90FFFFFF" />
                                </Trigger>
                                <Trigger Property="IsDragging" Value="True">
                                    <Setter TargetName="Bar" Property="Background" Value="#B0FFFFFF" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style TargetType="ScrollBar">
                <Setter Property="Background" Value="Transparent" />
                <Setter Property="Width" Value="10" />
                <Setter Property="MinWidth" Value="10" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ScrollBar">
                            <Grid Background="{TemplateBinding Background}">
                                <Track x:Name="PART_Track" IsDirectionReversed="True">
                                    <Track.DecreaseRepeatButton>
                                        <RepeatButton Command="ScrollBar.PageUpCommand" Style="{StaticResource ScrollPage}" />
                                    </Track.DecreaseRepeatButton>
                                    <Track.IncreaseRepeatButton>
                                        <RepeatButton Command="ScrollBar.PageDownCommand" Style="{StaticResource ScrollPage}" />
                                    </Track.IncreaseRepeatButton>
                                    <Track.Thumb>
                                        <Thumb Style="{StaticResource ScrollThumb}" />
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
                <Style.Triggers>
                    <Trigger Property="Orientation" Value="Horizontal">
                        <Setter Property="Width" Value="Auto" />
                        <Setter Property="MinWidth" Value="0" />
                        <Setter Property="Height" Value="10" />
                        <Setter Property="MinHeight" Value="10" />
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ScrollBar">
                                    <Grid Background="{TemplateBinding Background}">
                                        <Track x:Name="PART_Track">
                                            <Track.DecreaseRepeatButton>
                                                <RepeatButton Command="ScrollBar.PageLeftCommand" Style="{StaticResource ScrollPage}" />
                                            </Track.DecreaseRepeatButton>
                                            <Track.IncreaseRepeatButton>
                                                <RepeatButton Command="ScrollBar.PageRightCommand" Style="{StaticResource ScrollPage}" />
                                            </Track.IncreaseRepeatButton>
                                            <Track.Thumb>
                                                <Thumb Style="{StaticResource ScrollThumb}" />
                                            </Track.Thumb>
                                        </Track>
                                    </Grid>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Trigger>
                </Style.Triggers>
            </Style>

            <Style x:Key="SliderThumb" TargetType="Thumb">
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="Thumb">
                            <Grid Width="18" Height="18" Background="Transparent">
                                <Ellipse Fill="#FF454545" />
                                <Ellipse x:Name="Dot" Width="10" Height="10" Fill="#FF3B82F6" />
                            </Grid>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Dot" Property="Width" Value="12" />
                                    <Setter TargetName="Dot" Property="Height" Value="12" />
                                </Trigger>
                                <Trigger Property="IsDragging" Value="True">
                                    <Setter TargetName="Dot" Property="Width" Value="8" />
                                    <Setter TargetName="Dot" Property="Height" Value="8" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style TargetType="Slider">
                <Setter Property="IsMoveToPointEnabled" Value="True" />
                <Setter Property="Focusable" Value="False" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="Slider">
                            <Grid MinHeight="22" Background="Transparent">
                                <Border Height="4" CornerRadius="2" Background="#FF505050" VerticalAlignment="Center" Margin="2,0" />
                                <Track x:Name="PART_Track">
                                    <Track.DecreaseRepeatButton>
                                        <RepeatButton Command="Slider.DecreaseLarge" Style="{StaticResource ScrollPage}" />
                                    </Track.DecreaseRepeatButton>
                                    <Track.IncreaseRepeatButton>
                                        <RepeatButton Command="Slider.IncreaseLarge" Style="{StaticResource ScrollPage}" />
                                    </Track.IncreaseRepeatButton>
                                    <Track.Thumb>
                                        <Thumb Style="{StaticResource SliderThumb}" />
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="Switch" TargetType="ToggleButton">
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="FocusVisualStyle" Value="{x:Null}" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ToggleButton">
                            <Grid Width="40" Height="20" Background="Transparent">
                                <Border x:Name="Track" CornerRadius="10" Background="Transparent" BorderBrush="#B3FFFFFF" BorderThickness="1" />
                                <Ellipse x:Name="Knob" Width="12" Height="12" Fill="#D9FFFFFF" HorizontalAlignment="Left" Margin="4,0,0,0" />
                            </Grid>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsChecked" Value="True">
                                    <Setter TargetName="Track" Property="Background" Value="#FF3B82F6" />
                                    <Setter TargetName="Track" Property="BorderBrush" Value="#FF3B82F6" />
                                    <Setter TargetName="Knob" Property="Fill" Value="White" />
                                    <Setter TargetName="Knob" Property="HorizontalAlignment" Value="Right" />
                                    <Setter TargetName="Knob" Property="Margin" Value="0,0,4,0" />
                                </Trigger>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Knob" Property="Width" Value="14" />
                                    <Setter TargetName="Knob" Property="Height" Value="14" />
                                </Trigger>
                                <Trigger Property="IsEnabled" Value="False">
                                    <Setter Property="Opacity" Value="0.4" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="Field" TargetType="TextBox">
                <Setter Property="Background" Value="#FF1E1E1E" />
                <Setter Property="Foreground" Value="White" />
                <Setter Property="CaretBrush" Value="White" />
                <Setter Property="SelectionBrush" Value="#FF3B82F6" />
                <Setter Property="BorderBrush" Value="#FF4A4A4A" />
                <Setter Property="BorderThickness" Value="1" />
                <Setter Property="Padding" Value="6,4" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="TextBox">
                            <Border x:Name="Box" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                                    BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="5">
                                <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" Focusable="False"
                                              HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden" />
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsKeyboardFocused" Value="True">
                                    <Setter TargetName="Box" Property="BorderBrush" Value="#FF3B82F6" />
                                </Trigger>
                                <Trigger Property="IsEnabled" Value="False">
                                    <Setter Property="Opacity" Value="0.5" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>
        </ResourceDictionary>
        """;
}
