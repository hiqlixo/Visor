using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Native;

namespace Visor.Ui;

/// <summary>
/// Aparência escura comum às janelas do app: menus de clique direito, dicas, barras de rolagem,
/// controles deslizantes e chaves liga/desliga no estilo do Windows 11. Os estilos são lidos
/// de XAML uma vez por thread (cada um pertence à thread que o criou, e os testes abrem janelas
/// em várias).
/// </summary>
internal static class Theme
{
    public static Color AccentColor => Palette.Accent;

    public static Brush Accent { get; } = Frozen(Palette.Accent);

    public static Brush AccentSoft { get; } = Frozen(Palette.AccentSoft);

    public static Brush AccentText { get; } = Frozen(Palette.AccentText);

    /// <summary>Em volta da imagem e dentro das miniaturas.</summary>
    public static Brush Well { get; } = Frozen(Palette.Well);

    /// <summary>Campos e trilhos.</summary>
    public static Brush Sunken { get; } = Frozen(Palette.Sunken);

    public static Brush Sidebar { get; } = Frozen(Palette.Sidebar);

    /// <summary>Fundo das janelas.</summary>
    public static Brush Window { get; } = Frozen(Palette.Window);

    /// <summary>Barras de ferramentas.</summary>
    public static Brush Bar { get; } = Frozen(Palette.Bar);

    /// <summary>Cartões.</summary>
    public static Brush Card { get; } = Frozen(Palette.Card);

    /// <summary>Painéis que flutuam sobre a imagem ou a tela (deixam passar um pouco do que está embaixo).</summary>
    public static Brush Floating { get; } = Frozen(Color.FromArgb(0xF5, Palette.Popup.R, Palette.Popup.G, Palette.Popup.B));

    /// <summary>Botões comuns.</summary>
    public static Brush Control { get; } = Frozen(Palette.Control);

    public static Brush ControlHover { get; } = Frozen(Palette.ControlHover);

    public static Brush Line { get; } = Frozen(Palette.Line);

    public static Brush LineStrong { get; } = Frozen(Palette.LineStrong);

    public static Brush Hover { get; } = Frozen(Palette.Hover);

    public static Brush Dim { get; } = Frozen(Palette.TextDim);

    public static Brush Faint { get; } = Frozen(Palette.TextFaint);

    public static Brush Warning { get; } = Frozen(Palette.Warning);

    public static Brush Danger { get; } = Frozen(Palette.Danger);

    [ThreadStatic]
    private static ResourceDictionary? _resources;

    public static ResourceDictionary Resources => _resources ??= Parse<ResourceDictionary>(Xaml);

    private static readonly object XamlLock = new();

    /// <summary>
    /// Lê XAML, uma thread por vez: o leitor do WPF guarda um cache interno que quebra quando duas
    /// threads leem ao mesmo tempo (os testes abrem janelas em várias threads). As cores vêm da <see cref="Palette"/>:
    /// <c>@Accent@</c> no XAML vira a cor de mesmo nome.
    /// </summary>
    public static T Parse<T>(string xaml)
    {
        lock (XamlLock)
            return (T)XamlReader.Parse(Palette.Fill(xaml));
    }

    /// <summary>Chave liga/desliga (para um ToggleButton).</summary>
    public static Style Switch => (Style)Resources["Switch"];

    /// <summary>Chave liga/desliga com o nome ao lado (para um ToggleButton com texto).</summary>
    public static Style LabeledSwitch => (Style)Resources["LabeledSwitch"];

    /// <summary>Botão com texto: a cor vem do Background, e o contorno, do BorderBrush.</summary>
    public static Style Button => (Style)Resources["Button"];

    /// <summary>Uma das opções lado a lado de um <see cref="ChoicePanel"/>.</summary>
    public static Style Choice => (Style)Resources["Choice"];

    /// <summary>Linha de uma lateral de navegação (Button ou RadioButton; o escolhido fica marcado).</summary>
    public static Style NavItem => (Style)Resources["NavItem"];

    public static Style NavChoice => (Style)Resources["NavChoice"];

    /// <summary>Caixa de texto escura.</summary>
    public static Style Field => (Style)Resources["Field"];

    /// <summary>No Tag de um campo (Field), deixa a borda vermelha, com ou sem o foco. A cor posta direto no BorderBrush some com o foco.</summary>
    public const string FieldError = "erro";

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

    /// <summary>Barra de título escura, da cor do que vem logo embaixo dela (<paramref name="caption"/>), sem emenda.</summary>
    public static void DarkTitleBar(Window window, Color caption)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var enabled = 1;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
        // COLORREF: 0x00BBGGRR. Antes do Windows 11 o atributo não existe e a chamada só falha.
        var colorRef = caption.R | caption.G << 8 | caption.B << 16;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DwmwaCaptionColor, ref colorRef, sizeof(int));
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
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream("Visor.ico")!;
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
            <SolidColorBrush x:Key="{x:Static SystemColors.ControlBrushKey}" Color="@Well@" />

            <Style TargetType="ToolTip">
                <Setter Property="Foreground" Value="White" />
                <Setter Property="FontFamily" Value="Segoe UI" />
                <Setter Property="FontSize" Value="12" />
                <Setter Property="HasDropShadow" Value="False" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ToolTip">
                            <Border Background="@Popup@" BorderBrush="@LineStrong@" BorderThickness="1" CornerRadius="6"
                                    Padding="10,7" Margin="0,0,8,8" MaxWidth="420">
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
                            <Border Background="@Popup@" BorderBrush="@LineStrong@" BorderThickness="1" CornerRadius="10"
                                    Padding="5" Margin="0,0,10,10" MinWidth="200">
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
                            <Border x:Name="Box" Background="Transparent" CornerRadius="6" Padding="9,7,11,7">
                                <Grid>
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="28" />
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="Auto" />
                                    </Grid.ColumnDefinitions>
                                    <ContentPresenter ContentSource="Icon" VerticalAlignment="Center" HorizontalAlignment="Left" />
                                    <TextBlock x:Name="Check" Text="&#xE73E;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets"
                                               FontSize="12" Foreground="@AccentText@" VerticalAlignment="Center" Visibility="Collapsed" />
                                    <ContentPresenter Grid.Column="1" ContentSource="Header" RecognizesAccessKey="True"
                                                      VerticalAlignment="Center" Margin="0,0,28,0" />
                                    <TextBlock Grid.Column="2" Text="{TemplateBinding InputGestureText}" Foreground="@TextFaint@"
                                               VerticalAlignment="Center" />
                                </Grid>
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsHighlighted" Value="True">
                                    <Setter TargetName="Box" Property="Background" Value="@ControlHover@" />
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
                            <Border Height="1" Background="@LineStrong@" Opacity="0.7" Margin="6,5" />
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
                            <Border x:Name="Bar" Background="#38C8CEFF" CornerRadius="3" Margin="2" />
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Bar" Property="Background" Value="#70C8CEFF" />
                                </Trigger>
                                <Trigger Property="IsDragging" Value="True">
                                    <Setter TargetName="Bar" Property="Background" Value="#90C8CEFF" />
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
                            <Grid Width="16" Height="16" Background="Transparent">
                                <Ellipse Fill="White" />
                                <Ellipse x:Name="Dot" Width="8" Height="8" Fill="@Accent@" />
                            </Grid>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Dot" Property="Width" Value="10" />
                                    <Setter TargetName="Dot" Property="Height" Value="10" />
                                </Trigger>
                                <Trigger Property="IsDragging" Value="True">
                                    <Setter TargetName="Dot" Property="Width" Value="6" />
                                    <Setter TargetName="Dot" Property="Height" Value="6" />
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
                                <Border Height="4" CornerRadius="2" Background="@LineStrong@" VerticalAlignment="Center" Margin="2,0" />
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

            <!-- O contorno que aparece só ao chegar pelo Tab. -->
            <Style x:Key="FocusRing">
                <Setter Property="Control.Template">
                    <Setter.Value>
                        <ControlTemplate>
                            <Rectangle Margin="-3" RadiusX="9" RadiusY="9" Stroke="@AccentText@" StrokeThickness="2" />
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="Button" TargetType="ButtonBase">
                <Setter Property="Foreground" Value="White" />
                <Setter Property="Background" Value="@Control@" />
                <Setter Property="BorderBrush" Value="#14FFFFFF" />
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="FocusVisualStyle" Value="{StaticResource FocusRing}" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ButtonBase">
                            <Grid x:Name="Root">
                                <Border Background="{TemplateBinding Background}" CornerRadius="7" />
                                <Border x:Name="Veil" Background="White" CornerRadius="7" Opacity="0" />
                                <Border BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="7" Padding="12,6">
                                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                                </Border>
                            </Grid>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Veil" Property="Opacity" Value="0.09" />
                                </Trigger>
                                <Trigger Property="IsPressed" Value="True">
                                    <Setter TargetName="Veil" Property="Background" Value="Black" />
                                    <Setter TargetName="Veil" Property="Opacity" Value="0.16" />
                                </Trigger>
                                <Trigger Property="IsEnabled" Value="False">
                                    <Setter TargetName="Root" Property="Opacity" Value="0.4" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <!-- Opções lado a lado: o trilho é do ChoicePanel; a escolhida sobe um degrau. -->
            <Style x:Key="Choice" TargetType="RadioButton">
                <Setter Property="Foreground" Value="@TextDim@" />
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="FocusVisualStyle" Value="{StaticResource FocusRing}" />
                <Setter Property="Margin" Value="3" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="RadioButton">
                            <Border x:Name="Box" Background="Transparent" BorderBrush="Transparent" BorderThickness="1" CornerRadius="6"
                                    Padding="11,3,11,4" MinWidth="32">
                                <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter Property="Foreground" Value="White" />
                                    <Setter TargetName="Box" Property="Background" Value="@Hover@" />
                                </Trigger>
                                <Trigger Property="IsChecked" Value="True">
                                    <Setter Property="Foreground" Value="White" />
                                    <Setter TargetName="Box" Property="Background" Value="@ControlHover@" />
                                    <Setter TargetName="Box" Property="BorderBrush" Value="#1FFFFFFF" />
                                </Trigger>
                                <Trigger Property="IsEnabled" Value="False">
                                    <Setter TargetName="Box" Property="Opacity" Value="0.4" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="NavItem" TargetType="Button">
                <Setter Property="Foreground" Value="White" />
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="Padding" Value="10,6" />
                <Setter Property="FocusVisualStyle" Value="{StaticResource FocusRing}" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="Button">
                            <Border x:Name="Box" Background="Transparent" CornerRadius="7" Padding="{TemplateBinding Padding}">
                                <ContentPresenter HorizontalAlignment="Stretch" VerticalAlignment="Center" />
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Box" Property="Background" Value="@Hover@" />
                                </Trigger>
                                <Trigger Property="IsPressed" Value="True">
                                    <Setter TargetName="Box" Property="Opacity" Value="0.75" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="NavChoice" TargetType="RadioButton">
                <Setter Property="Foreground" Value="@TextDim@" />
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="Padding" Value="10,8" />
                <Setter Property="FocusVisualStyle" Value="{StaticResource FocusRing}" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="RadioButton">
                            <Border x:Name="Box" Background="Transparent" CornerRadius="7" Padding="{TemplateBinding Padding}">
                                <ContentPresenter HorizontalAlignment="Stretch" VerticalAlignment="Center" />
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Box" Property="Background" Value="@Hover@" />
                                </Trigger>
                                <Trigger Property="IsChecked" Value="True">
                                    <Setter Property="Foreground" Value="White" />
                                    <Setter TargetName="Box" Property="Background" Value="@Control@" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <!-- A bolinha desliza (120 ms) quando a pessoa muda; ao abrir a janela já aparece no lugar. -->
            <ControlTemplate x:Key="SwitchBody" TargetType="ToggleButton">
                <Grid x:Name="Root" Background="Transparent">
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="CheckStates">
                            <VisualStateGroup.Transitions>
                                <VisualTransition GeneratedDuration="0:0:0.12" />
                            </VisualStateGroup.Transitions>
                            <VisualState x:Name="Unchecked" />
                            <VisualState x:Name="Indeterminate" />
                            <VisualState x:Name="Checked">
                                <Storyboard>
                                    <DoubleAnimation Storyboard.TargetName="Slide" Storyboard.TargetProperty="X" To="18" Duration="0" />
                                    <DoubleAnimation Storyboard.TargetName="On" Storyboard.TargetProperty="Opacity" To="1" Duration="0" />
                                </Storyboard>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*" />
                        <ColumnDefinition Width="Auto" />
                    </Grid.ColumnDefinitions>
                    <ContentPresenter x:Name="Label" VerticalAlignment="Center" Margin="0,0,12,0" />
                    <Grid Grid.Column="1" Width="40" Height="22" VerticalAlignment="Center">
                        <Border x:Name="Off" CornerRadius="11" Background="@Sunken@" BorderBrush="@TextFaint@" BorderThickness="1" />
                        <Border x:Name="On" CornerRadius="11" Background="@Accent@" Opacity="0" />
                        <Ellipse x:Name="Knob" Width="14" Height="14" Fill="White" HorizontalAlignment="Left" Margin="4,0,0,0">
                            <Ellipse.RenderTransform>
                                <TranslateTransform x:Name="Slide" />
                            </Ellipse.RenderTransform>
                        </Ellipse>
                    </Grid>
                </Grid>
                <ControlTemplate.Triggers>
                    <Trigger Property="HasContent" Value="False">
                        <Setter TargetName="Label" Property="Visibility" Value="Collapsed" />
                    </Trigger>
                    <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="Off" Property="Background" Value="@ControlHover@" />
                        <Setter TargetName="On" Property="Background" Value="@AccentHover@" />
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                        <Setter TargetName="Root" Property="Opacity" Value="0.4" />
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>

            <Style x:Key="Switch" TargetType="ToggleButton">
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="FocusVisualStyle" Value="{StaticResource FocusRing}" />
                <Setter Property="Template" Value="{StaticResource SwitchBody}" />
            </Style>

            <Style x:Key="LabeledSwitch" TargetType="ToggleButton" BasedOn="{StaticResource Switch}">
                <Setter Property="Foreground" Value="White" />
            </Style>

            <Style TargetType="CheckBox">
                <Setter Property="Foreground" Value="White" />
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="FocusVisualStyle" Value="{StaticResource FocusRing}" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="CheckBox">
                            <StackPanel Orientation="Horizontal" Background="Transparent">
                                <Border x:Name="Box" Width="18" Height="18" CornerRadius="5" Background="@Sunken@" BorderBrush="@TextFaint@" BorderThickness="1"
                                        VerticalAlignment="Center">
                                    <TextBlock x:Name="Mark" Text="&#xE73E;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="11" Foreground="White"
                                               HorizontalAlignment="Center" VerticalAlignment="Center" Visibility="Collapsed" />
                                </Border>
                                <ContentPresenter VerticalAlignment="Center" Margin="8,0,0,1" RecognizesAccessKey="True" />
                            </StackPanel>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Box" Property="BorderBrush" Value="@AccentText@" />
                                </Trigger>
                                <Trigger Property="IsChecked" Value="True">
                                    <Setter TargetName="Box" Property="Background" Value="@Accent@" />
                                    <Setter TargetName="Box" Property="BorderBrush" Value="@Accent@" />
                                    <Setter TargetName="Mark" Property="Visibility" Value="Visible" />
                                </Trigger>
                                <Trigger Property="IsEnabled" Value="False">
                                    <Setter Property="Opacity" Value="0.4" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style TargetType="ProgressBar">
                <Setter Property="Foreground" Value="@Accent@" />
                <Setter Property="Background" Value="@Control@" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ProgressBar">
                            <Grid>
                                <Border x:Name="PART_Track" Background="{TemplateBinding Background}" CornerRadius="2" />
                                <Border x:Name="PART_Indicator" Background="{TemplateBinding Foreground}" CornerRadius="2" HorizontalAlignment="Left" />
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style x:Key="Field" TargetType="TextBox">
                <Setter Property="Background" Value="@Sunken@" />
                <Setter Property="Foreground" Value="White" />
                <Setter Property="CaretBrush" Value="White" />
                <Setter Property="SelectionBrush" Value="@Accent@" />
                <Setter Property="BorderBrush" Value="@LineStrong@" />
                <Setter Property="BorderThickness" Value="1" />
                <Setter Property="Padding" Value="6,4" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="TextBox">
                            <Border x:Name="Box" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                                    BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="7">
                                <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" Focusable="False"
                                              HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden" />
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                    <Setter TargetName="Box" Property="BorderBrush" Value="@TextFaint@" />
                                </Trigger>
                                <Trigger Property="IsKeyboardFocused" Value="True">
                                    <Setter TargetName="Box" Property="BorderBrush" Value="@Accent@" />
                                </Trigger>
                                <!-- Depois do mouse e do foco, para valer sobre os dois. -->
                                <Trigger Property="Tag" Value="erro">
                                    <Setter TargetName="Box" Property="BorderBrush" Value="@Danger@" />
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
