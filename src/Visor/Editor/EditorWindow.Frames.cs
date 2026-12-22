using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Infrastructure;
using Visor.Recording;

namespace Visor.Editor;

/// <summary>
/// GIF animado no editor: a faixa de quadros embaixo da imagem (tocar e parar, passar de quadro, apagar, duplicar,
/// inverter, mudar o tempo e a velocidade), em que quadros cada anotação aparece e a gravação do GIF inteiro.
/// As anotações, o recorte e a moldura valem para todos os quadros; girar, espelhar, redimensionar e ajustar também.
/// </summary>
internal partial class EditorWindow
{
    private const double ThumbHeight = 46;

    // A miniatura de cada quadro, pelo quadro guardado (apagar outros, mudar o tempo ou inverter não refazem nada).
    private static readonly ConditionalWeakTable<object, BitmapSource> FrameThumbs = new();

    [ThreadStatic]
    private static DataTemplate? _frameTemplate;

    [ThreadStatic]
    private static ControlTemplate? _frameItemTemplate;

    private int _frame;          // o quadro mostrado
    private bool _playing;
    private GifAnimation? _stripOf; // a animação que a faixa mostra
    private int _thumbTicket;
    private bool _syncingStrip;
    private readonly List<FrameItem> _frameItems = [];
    private ListBox _strip = null!;
    private TextBlock _frameText = null!;
    private TextBlock _playGlyph = null!;
    private TextBox _delayBox = null!;
    private StackPanel _spanOptions = null!;
    private TextBlock _spanText = null!;
    private ToggleButton _onlyHere = null!;

    /// <summary>O GIF está tocando.</summary>
    internal bool IsAnimating => _playing;

    /// <summary>O quadro mostrado (0 numa imagem parada).</summary>
    internal int CurrentFrame => _frame;

    /// <summary>Os quadros marcados na faixa (Shift e Ctrl + clique marcam vários); sem nenhum, o mostrado.</summary>
    internal IReadOnlyList<int> SelectedFrames
    {
        get
        {
            var marked = _strip.SelectedItems.OfType<FrameItem>().Select(i => i.Index).Where(i => i < _document.FrameCount).Order().ToList();
            return marked.Count > 0 ? marked : [_frame];
        }
    }

    /// <summary>Marca estes quadros na faixa (para os testes e para o "Apagar" depois de marcar com o mouse).</summary>
    internal void SelectFrames(IEnumerable<int> indices)
    {
        _syncingStrip = true;
        try
        {
            _strip.SelectedItems.Clear();
            foreach (var index in indices)
            {
                if (index >= 0 && index < _frameItems.Count)
                    _strip.SelectedItems.Add(_frameItems[index]);
            }
        }
        finally
        {
            _syncingStrip = false;
        }
    }

    /// <summary>Monta a barra dos quadros (uma vez, no construtor); ela só aparece num GIF animado.</summary>
    private void InitFrames()
    {
        Button Bar(object content, string tip, Action click)
        {
            var button = new Button { Style = (Style)FindResource("BarButton"), Content = content, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) =>
            {
                CommitText();
                click();
            };
            return button;
        }
        TextBlock Glyph(string glyph, double size = 13) => new() { Text = glyph, Style = (Style)FindResource("Glyph"), FontSize = size };
        TextBlock Label(string text) => new() { Text = text, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        System.Windows.Shapes.Rectangle Separator() => new() { Width = 1, Height = 18, Margin = new Thickness(6, 0, 6, 0), Fill = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)) };

        _playGlyph = Glyph("\uE768", 14);
        _frameText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), MinWidth = 150 };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(Bar(_playGlyph, "Tocar ou parar (K)", TogglePlay));
        left.Children.Add(Bar(Glyph("\uE892", 12), "Quadro anterior (vírgula)", () => StepFrame(-1)));
        left.Children.Add(Bar(Glyph("\uE893", 12), "Próximo quadro (ponto)", () => StepFrame(1)));
        left.Children.Add(_frameText);

        // Em que quadros a anotação selecionada aparece; sem seleção, a opção das próximas.
        _spanText = Label("");
        _spanOptions = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        _spanOptions.Children.Add(Separator());
        _spanOptions.Children.Add(_spanText);
        _spanOptions.Children.Add(Bar(new TextBlock { Text = "Todos" }, "A anotação aparece em todos os quadros", () => SetAnnotationFrames(SpanChoice.All)));
        _spanOptions.Children.Add(Bar(new TextBlock { Text = "Só este" }, "A anotação aparece só neste quadro", () => SetAnnotationFrames(SpanChoice.OnlyHere)));
        _spanOptions.Children.Add(Bar(new TextBlock { Text = "Daqui em diante" }, "Deste quadro até o último", () => SetAnnotationFrames(SpanChoice.FromHere)));
        _spanOptions.Children.Add(Bar(new TextBlock { Text = "Até aqui" }, "Do primeiro quadro até este", () => SetAnnotationFrames(SpanChoice.UntilHere)));
        _onlyHere = new ToggleButton
        {
            Content = new TextBlock { Text = "Novas só neste quadro", Margin = new Thickness(8, 0, 8, 0) },
            Style = (Style)FindResource("ToggleTool"),
            Width = double.NaN,
            Height = 28,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Ligado: cada anotação desenhada aparece só no quadro em que foi feita (para acompanhar algo que se mexe). Desligado: em todos.",
        };
        // O modelo do ToggleTool tem largura fixa de botão de ícone: aqui o texto precisa de espaço.
        _onlyHere.Template = OnlyHereTemplate();
        _onlyHere.Checked += (_, _) => UpdateNewFrames();
        _onlyHere.Unchecked += (_, _) => UpdateNewFrames();
        var middle = new StackPanel { Orientation = Orientation.Horizontal };
        middle.Children.Add(Separator());
        middle.Children.Add(_onlyHere);
        middle.Children.Add(_spanOptions);

        _delayBox = new TextBox
        {
            Width = 52,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
            Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)),
            Padding = new Thickness(2, 1, 2, 1),
            ToolTip = "Quanto tempo o quadro fica na tela, em segundos (Enter aplica aos quadros marcados)",
        };
        _delayBox.LostKeyboardFocus += (_, _) => ApplyDelayBox();
        var speed = Bar(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "Velocidade" }, Glyph("\uE70D", 9) } }, "Toda a animação mais rápida ou mais lenta", () => { });
        speed.Click += (_, _) => OpenSpeedMenu(speed);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Label("Tempo do quadro"));
        right.Children.Add(_delayBox);
        right.Children.Add(Label("s"));
        right.Children.Add(speed);
        right.Children.Add(Separator());
        right.Children.Add(Bar(Glyph("\uE8C8"), "Duplicar o quadro mostrado", DuplicateFrame));
        right.Children.Add(Bar(Glyph("\uE8AB"), "Inverter a ordem dos quadros", ReverseFrames));
        right.Children.Add(Bar(Glyph("\uE74D"), "Apagar os quadros marcados na faixa (Delete com a faixa em foco)", DeleteFrames));

        var top = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        top.Children.Add(left);
        top.Children.Add(right);
        DockPanel.SetDock(middle, Dock.Left);
        top.Children.Add(middle);

        _strip = new ListBox
        {
            SelectionMode = SelectionMode.Extended,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.White,
            Height = ThumbHeight + 40,
            ItemTemplate = _frameTemplate ??= Ui.Theme.Parse<DataTemplate>("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <StackPanel>
                        <Border Name="Box" Width="{Binding Width}" Height="46" CornerRadius="3" Background="#FF2A2A2A"
                                BorderThickness="2" BorderBrush="Transparent">
                            <Image Source="{Binding Thumb}" Stretch="Uniform" RenderOptions.BitmapScalingMode="HighQuality" />
                        </Border>
                        <TextBlock Text="{Binding Label}" FontSize="10.5" Foreground="#B3FFFFFF" HorizontalAlignment="Center" Margin="0,2,0,0" />
                    </StackPanel>
                    <DataTemplate.Triggers>
                        <DataTrigger Binding="{Binding IsCurrent}" Value="True">
                            <Setter TargetName="Box" Property="BorderBrush" Value="White" />
                        </DataTrigger>
                    </DataTemplate.Triggers>
                </DataTemplate>
                """),
            ItemContainerStyle = FrameItemStyle(),
            ItemsPanel = HorizontalPanel(),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_strip, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_strip, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_strip, true);
        VirtualizingPanel.SetVirtualizationMode(_strip, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(_strip, true);
        _strip.ItemsSource = _frameItems;
        _strip.SelectionChanged += (_, e) =>
        {
            if (_syncingStrip || e.AddedItems.Count != 1 || e.AddedItems[0] is not FrameItem item)
                return;
            Pause();
            ShowFrame(item.Index, follow: false);
        };
        // A roda do mouse anda pela faixa de lado (sem Shift).
        _strip.PreviewMouseWheel += (_, e) =>
        {
            if (FindScroller(_strip) is not { } scroller)
                return;
            scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - Math.Sign(e.Delta) * 3);
            e.Handled = true;
        };

        var panel = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        panel.Children.Add(_strip);
        FramesBar.Child = panel;

        // Tocando, um clique na imagem para no quadro mostrado (para desenhar nele).
        _canvas.PreviewMouseDown += (_, _) => Pause();
        _canvas.SelectionChanged += UpdateSpanOptions;
    }

    private static ItemsPanelTemplate HorizontalPanel()
    {
        var factory = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        factory.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Horizontal);
        return new ItemsPanelTemplate(factory);
    }

    private static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer scroller)
                return scroller;
            if (FindScroller(child) is { } found)
                return found;
        }
        return null;
    }

    private static Style FrameItemStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(TemplateProperty, _frameItemTemplate ??= Ui.Theme.Parse<ControlTemplate>("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListBoxItem">
                <Border Name="Box" Background="Transparent" CornerRadius="5" Padding="4,3,4,2" Margin="0,0,2,0">
                    <ContentPresenter />
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="Box" Property="Background" Value="#1FFFFFFF" />
                    </Trigger>
                    <Trigger Property="IsSelected" Value="True">
                        <Setter TargetName="Box" Property="Background" Value="#663B82F6" />
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """)));
        return style;
    }

    private static ControlTemplate OnlyHereTemplate() => Ui.Theme.Parse<ControlTemplate>("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ToggleButton">
            <Border Name="Box" Height="28" CornerRadius="5" Background="Transparent">
                <ContentPresenter VerticalAlignment="Center" />
            </Border>
            <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="Box" Property="Background" Value="#2EFFFFFF" />
                </Trigger>
                <Trigger Property="IsChecked" Value="True">
                    <Setter TargetName="Box" Property="Background" Value="#FF3B82F6" />
                </Trigger>
            </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    /// <summary>Imagem nova no documento: num GIF animado, mostra a barra dos quadros e começa a tocar.</summary>
    private void StartFrames()
    {
        Pause();
        _frame = 0;
        _canvas.FrameIndex = 0;
        _onlyHere.IsChecked = false;
        RefreshFrames();
        if (_document.IsAnimated)
            Play();
    }

    /// <summary>Depois de cada mudança no documento: a faixa acompanha os quadros (apagados, girados, outro tempo).</summary>
    private void RefreshFrames()
    {
        var animation = _document.Animation;
        FramesBar.Visibility = animation is null ? Visibility.Collapsed : Visibility.Visible;
        if (animation is null)
        {
            Pause();
            _stripOf = null;
            _frameItems.Clear();
            _strip.Items.Refresh();
            _frame = 0;
            _canvas.FrameIndex = 0;
            return;
        }
        if (_frame >= animation.Count)
            _frame = animation.Count - 1;
        if (!ReferenceEquals(_stripOf, animation))
            BuildStrip(animation);
        ShowFrame(_frame, follow: false);
        UpdateSpanOptions();
    }

    private void BuildStrip(GifAnimation animation)
    {
        var selected = _strip.SelectedItems.OfType<FrameItem>().Select(i => i.Index).Where(i => i < animation.Count).ToList();
        _stripOf = animation;
        var width = Math.Clamp(ThumbHeight * animation.Width / Math.Max(1, animation.Height), 24, 140);
        _frameItems.Clear();
        var missing = new List<FrameItem>();
        for (var i = 0; i < animation.Count; i++)
        {
            var item = new FrameItem(i, width, $"{i + 1} · {Seconds(animation.Delays[i])}");
            if (FrameThumbs.TryGetValue(animation.KeyOf(i), out var thumb))
                item.Thumb = thumb;
            else
                missing.Add(item);
            _frameItems.Add(item);
        }
        _syncingStrip = true;
        try
        {
            _strip.Items.Refresh();
            foreach (var index in selected.Where(i => i != _frame))
                _strip.SelectedItems.Add(_frameItems[index]);
        }
        finally
        {
            _syncingStrip = false;
        }
        LoadThumbs(animation, missing);
    }

    /// <summary>As miniaturas da faixa, uma de cada vez, fora da thread da janela.</summary>
    private void LoadThumbs(GifAnimation animation, List<FrameItem> missing)
    {
        var ticket = ++_thumbTicket;
        if (missing.Count == 0)
            return;
        var height = (int)Math.Ceiling(ThumbHeight * VisualTreeHelper.GetDpi(this).DpiScaleY);
        Task.Run(() =>
        {
            foreach (var item in missing)
            {
                if (_closed || ticket != _thumbTicket)
                    return;
                var key = animation.KeyOf(item.Index);
                if (!FrameThumbs.TryGetValue(key, out var thumb))
                {
                    thumb = Thumbnail(animation.Bgra(item.Index), animation.Width, animation.Height, height);
                    FrameThumbs.AddOrUpdate(key, thumb);
                }
                Dispatcher.BeginInvoke(() => item.Thumb = thumb);
            }
        });
    }

    /// <summary>Miniatura com <paramref name="height"/> pixels de altura: média de cada bloco (nítida o bastante e rápida).</summary>
    internal static BitmapSource Thumbnail(byte[] bgra, int width, int height, int target)
    {
        target = Math.Clamp(target, 1, height);
        var w = Math.Max(1, (int)Math.Round((double)width * target / height));
        var output = new byte[w * target * 4];
        for (var y = 0; y < target; y++)
        {
            int y0 = y * height / target, y1 = Math.Max(y0 + 1, (y + 1) * height / target);
            for (var x = 0; x < w; x++)
            {
                int x0 = x * width / w, x1 = Math.Max(x0 + 1, (x + 1) * width / w);
                // Até 4 × 4 amostras por bloco: o bastante para não serrilhar, sem passar por todos os pixels.
                int stepX = Math.Max(1, (x1 - x0) / 4), stepY = Math.Max(1, (y1 - y0) / 4);
                long b = 0, g = 0, r = 0, a = 0, n = 0;
                for (var sy = y0; sy < y1; sy += stepY)
                {
                    for (var sx = x0; sx < x1; sx += stepX)
                    {
                        var i = (sy * width + sx) * 4;
                        b += bgra[i];
                        g += bgra[i + 1];
                        r += bgra[i + 2];
                        a += bgra[i + 3];
                        n++;
                    }
                }
                var o = (y * w + x) * 4;
                output[o] = (byte)(b / n);
                output[o + 1] = (byte)(g / n);
                output[o + 2] = (byte)(r / n);
                output[o + 3] = (byte)(a / n);
            }
        }
        var bitmap = BitmapSource.Create(w, target, 96, 96, PixelFormats.Bgra32, null, output, w * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static string Seconds(TimeSpan time) => $"{time.TotalSeconds.ToString("0.0#", Portuguese)} s";

    // Tocar e passar de quadro

    internal void Play()
    {
        if (_document.Animation is not { } animation || animation.Count < 2)
            return;
        _playing = true;
        _playGlyph.Text = "\uE769";
        _animationTimer.Interval = animation.Delays[Math.Min(_frame, animation.Count - 1)];
        _animationTimer.Start();
    }

    internal void Pause()
    {
        _animationTimer.Stop();
        if (!_playing)
            return;
        _playing = false;
        _playGlyph.Text = "\uE768";
        UpdateSpanOptions(); // as anotações novas ("só neste quadro") vão para o quadro em que parou
    }

    internal void TogglePlay()
    {
        if (_playing)
            Pause();
        else
            Play();
    }

    /// <summary>Passa para o quadro seguinte (o timer chama; os testes também).</summary>
    internal void StepAnimation()
    {
        if (_document.Animation is not { } animation)
            return;
        ShowFrame((_frame + 1) % animation.Count, follow: true);
        _animationTimer.Interval = animation.Delays[_frame];
    }

    /// <summary>Vírgula e ponto: o quadro anterior ou o próximo (parando a animação).</summary>
    internal void StepFrame(int delta)
    {
        if (_document.Animation is not { } animation)
            return;
        Pause();
        var next = ((_frame + delta) % animation.Count + animation.Count) % animation.Count;
        ShowFrame(next, follow: true);
        SelectFrames([next]);
    }

    /// <param name="follow">A faixa rola até o quadro (tocando, ou pelas teclas).</param>
    internal void ShowFrame(int index, bool follow)
    {
        var count = _document.FrameCount;
        index = Math.Clamp(index, 0, count - 1);
        _frame = index;
        _canvas.FrameIndex = index;
        foreach (var item in _frameItems)
            item.IsCurrent = item.Index == index;
        if (follow && index < _frameItems.Count)
            _strip.ScrollIntoView(_frameItems[index]);
        if (_document.Animation is { } animation)
        {
            _frameText.Text = $"Quadro {index + 1} de {count}  ·  {Preview.FilePreview.Seconds(animation.Start(index))} de {Preview.FilePreview.Seconds(animation.Duration)}";
            if (!_delayBox.IsKeyboardFocusWithin)
                _delayBox.Text = animation.Delays[index].TotalSeconds.ToString("0.0#", Portuguese);
        }
        if (!_playing)
            UpdateSpanOptions();
    }

    // Editar os quadros

    internal void DeleteFrames()
    {
        if (_document.Animation is not { } animation)
            return;
        var frames = SelectedFrames;
        if (frames.Count >= animation.Count)
        {
            ShowHint("O GIF precisa ficar com pelo menos um quadro.");
            return;
        }
        Pause();
        var first = frames.Min();
        _canvas.Select(null);
        if (!_document.RemoveFrames([.. frames]))
            return;
        SelectFrames([]);
        ShowFrame(Math.Min(first, _document.FrameCount - 1), follow: true);
        ShowStatus(frames.Count == 1 ? "1 quadro apagado (Ctrl+Z desfaz)" : $"{frames.Count} quadros apagados (Ctrl+Z desfaz)");
    }

    internal void DuplicateFrame()
    {
        if (!_document.IsAnimated)
            return;
        Pause();
        var index = _frame;
        _document.DuplicateFrame(index);
        ShowFrame(index + 1, follow: true);
        ShowStatus($"Quadro {index + 1} duplicado");
    }

    internal void ReverseFrames()
    {
        if (!_document.IsAnimated)
            return;
        var last = _document.FrameCount - 1;
        _document.ReverseFrames();
        ShowFrame(last - _frame, follow: true);
        ShowStatus("Quadros de trás para a frente (Ctrl+Z desfaz)");
    }

    /// <summary>O tempo digitado vale para os quadros marcados (ou o mostrado).</summary>
    internal void SetFrameDelay(TimeSpan delay)
    {
        if (!_document.IsAnimated)
            return;
        var frames = SelectedFrames;
        _document.SetDelays([.. frames], delay);
        ShowStatus(frames.Count == 1 ? $"O quadro {frames[0] + 1} fica {Seconds(_document.Animation!.Delays[frames[0]])}" : $"{frames.Count} quadros com {Seconds(_document.Animation!.Delays[frames[0]])} cada");
    }

    private void ApplyDelayBox()
    {
        if (!_document.IsAnimated)
            return;
        var text = _delayBox.Text.Trim().Replace('.', ',');
        if (double.TryParse(text, NumberStyles.Float, Portuguese, out var seconds) && seconds > 0)
            SetFrameDelay(TimeSpan.FromSeconds(seconds));
        if (_document.Animation is { } now)
            _delayBox.Text = now.Delays[Math.Min(_frame, now.Count - 1)].TotalSeconds.ToString("0.0#", Portuguese);
    }

    private void OpenSpeedMenu(FrameworkElement anchor)
    {
        var menu = Ui.Theme.Menu();
        foreach (var (label, factor) in new[] { ("2× mais rápido", 2.0), ("1,5× mais rápido", 1.5), ("1,25× mais rápido", 1.25), ("1,25× mais lento", 0.8), ("1,5× mais lento", 1 / 1.5), ("2× mais lento", 0.5) })
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => ChangeSpeed(factor);
            menu.Items.Add(item);
        }
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    internal void ChangeSpeed(double factor)
    {
        if (_document.Animation is not { } before)
            return;
        _document.ChangeSpeed(factor);
        var after = _document.Animation!;
        ShowStatus(ReferenceEquals(before, after) ? "A velocidade não mudou (cada quadro fica pelo menos 0,02 s)" : $"Duração: {Preview.FilePreview.Seconds(after.Duration)} (era {Preview.FilePreview.Seconds(before.Duration)})");
    }

    // Em que quadros as anotações aparecem

    internal enum SpanChoice
    {
        All,
        OnlyHere,
        FromHere,
        UntilHere,
    }

    internal void SetAnnotationFrames(SpanChoice choice)
    {
        if (!_document.IsAnimated || _canvas.Selection.Count == 0)
            return;
        var last = _document.FrameCount - 1;
        FrameSpan? span = choice switch
        {
            SpanChoice.OnlyHere => new FrameSpan(_frame, _frame),
            SpanChoice.FromHere => new FrameSpan(_frame, last),
            SpanChoice.UntilHere => new FrameSpan(0, _frame),
            _ => null,
        };
        var selection = _canvas.Selection.ToList();
        _document.SetFrames(selection, span);
        _canvas.SelectMany(selection);
        UpdateSpanOptions();
    }

    private void UpdateNewFrames() =>
        _document.NewFrames = _onlyHere.IsChecked == true && _document.IsAnimated ? new FrameSpan(_frame, _frame) : null;

    /// <summary>Com anotações selecionadas, os botões dos quadros delas; sem, a opção das próximas.</summary>
    private void UpdateSpanOptions()
    {
        UpdateNewFrames();
        if (!_document.IsAnimated)
            return;
        var selected = _canvas.SelectedAnnotations;
        _spanOptions.Visibility = selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _onlyHere.Visibility = selected.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (selected.Count == 0)
            return;
        var spans = selected.Select(a => a.Frames).Distinct().ToList();
        _spanText.Text = spans.Count > 1 ? "Aparecem em quadros diferentes:"
            : spans[0] is not { } span ? (selected.Count == 1 ? "Aparece em todos os quadros:" : "Aparecem em todos os quadros:")
            : span.First == span.Last ? $"Aparece{(selected.Count == 1 ? "" : "m")} só no quadro {span.First + 1}:"
            : $"Aparece{(selected.Count == 1 ? "" : "m")} nos quadros {span.First + 1} a {span.Last + 1}:";
    }

    // Teclas da faixa e do tempo

    /// <summary>
    /// Com o foco na faixa, as setas andam por ela e Delete apaga os quadros marcados; no tempo do quadro, Enter
    /// aplica e Esc desiste. Null: a tecla segue para as do editor.
    /// </summary>
    private bool? FramesKey(object source, Key key, ModifierKeys modifiers)
    {
        if (source is DependencyObject element && ReferenceEquals(element, _delayBox))
        {
            if (key == Key.Enter)
            {
                ApplyDelayBox();
                _canvas.Focus();
                return true;
            }
            if (key == Key.Escape)
            {
                if (_document.Animation is { } animation)
                    _delayBox.Text = animation.Delays[_frame].TotalSeconds.ToString("0.0#", Portuguese);
                _canvas.Focus();
                return true;
            }
            return false; // digitando o tempo
        }
        if (!_strip.IsKeyboardFocusWithin)
            return null;
        switch (key)
        {
            case Key.Delete or Key.Back when modifiers == ModifierKeys.None:
                DeleteFrames();
                return true;
            case Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown:
                return false; // a faixa anda (e mostra o quadro)
            case Key.A when modifiers == ModifierKeys.Control:
                return false; // marca todos os quadros
            default:
                return null;
        }
    }

    // Gravar o GIF inteiro

    internal static bool IsGif(string path) => System.IO.Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);

    /// <summary>Formatos em que o editor grava: os do WIC (PNG, JPEG, BMP, TIFF) e o GIF (escrito à mão, com todos os quadros).</summary>
    internal static bool CanSaveTo(string path) => ImageFiles.CanSave(path) || IsGif(path);

    /// <summary>A partir de quantos pixels (todos os quadros somados) gravar o GIF mostra o andamento; abaixo, leva menos de um segundo.</summary>
    internal static long GifProgressFrom { get; set; } = 20_000_000;

    /// <summary>Grava o GIF com todos os quadros. False = a pessoa cancelou no meio, e o arquivo continua como estava.</summary>
    private bool WriteGif(string path)
    {
        var (width, height) = _document.OutputSize;
        if ((long)width * height * _document.FrameCount >= GifProgressFrom)
        {
            if (GifProgressDialog.Encode(this, _document) is not { } gif)
            {
                ShowStatus("Gravação do GIF cancelada: o arquivo continua como estava");
                return false;
            }
            SafeFile.WriteAllBytes(path, gif);
            return true;
        }
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            SafeFile.WriteAllBytes(path, EncodeGif(_document));
            return true;
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>
    /// O GIF da imagem editada: cada quadro com as anotações dele, o recorte e a moldura, no tempo dele. Numa imagem
    /// parada, um quadro só. Transparente se a base é transparente (e sem moldura).
    /// </summary>
    internal static byte[] EncodeGif(EditorDocument document)
    {
        var (width, height) = document.OutputSize;
        var alpha = EditorRenderer.HasAlpha(document);
        using var output = new MemoryStream();
        var writer = new GifWriter(output, width, height, transparency: alpha);
        var bgra = new byte[width * height * 4];
        var time = TimeSpan.Zero;
        for (var i = 0; i < document.FrameCount; i++)
        {
            CopyFrame(document, i, bgra, width, alpha);
            writer.Add(bgra, time);
            time += document.Animation?.Delays[i] ?? TimeSpan.Zero;
        }
        writer.Finish(time);
        return output.ToArray();
    }

    /// <summary>O quadro <paramref name="frame"/> como fica no GIF, em BGRA (na thread da janela, que é a do desenho).</summary>
    internal static void CopyFrame(EditorDocument document, int frame, byte[] bgra, int width, bool alpha)
    {
        EditorRenderer.Render(document, frame).CopyPixels(bgra, width * 4, 0);
        if (alpha)
            return;
        // Sem alfa (Bgr32), o 4º byte não conta: sempre opaco, para o GIF comparar os quadros pelo que se vê.
        for (var p = 3; p < bgra.Length; p += 4)
            bgra[p] = 255;
    }

    /// <summary>Um quadro na faixa: a miniatura, o número e o tempo, e se é o mostrado.</summary>
    internal sealed class FrameItem(int index, double width, string label) : INotifyPropertyChanged
    {
        private BitmapSource? _thumb;
        private bool _current;

        public int Index { get; } = index;

        public double Width { get; } = width;

        public string Label { get; } = label;

        public BitmapSource? Thumb
        {
            get => _thumb;
            set
            {
                _thumb = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb)));
            }
        }

        public bool IsCurrent
        {
            get => _current;
            set
            {
                if (_current == value)
                    return;
                _current = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
