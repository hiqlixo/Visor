using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Visor.Capture;
using Visor.Editor;
using Visor.Infrastructure;
using Visor.Native;
using Visor.Ui;

namespace Visor.Preview;

/// <summary>
/// Pré-visualização rápida, como o Quick Look do macOS: Espaço sobre um arquivo (no Explorer, nas capturas
/// recentes, no converter/PDF) abre esta janela sem tirar o foco de onde a pessoa estava, e Espaço de novo fecha.
/// Uma só de cada vez; quem abriu pode trocar o arquivo mostrado (<see cref="Follow"/>) quando a seleção muda.
/// </summary>
internal sealed class PreviewWindow : DarkDialog
{
    private const double HeaderHeight = 44;
    private static readonly Brush Backdrop = Frozen(Color.FromRgb(0x1B, 0x1B, 0x1B));
    private static readonly Brush TextBack = Frozen(Color.FromRgb(0x1E, 0x1E, 0x1E));

    private static PreviewWindow? _open;

    private readonly Grid _root = new();
    private readonly Border _body = new() { Background = Backdrop };
    private readonly TextBlock _details = new() { Foreground = Theme.Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _pager = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _pageText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), FontSize = 12.5 };
    private readonly Button _open1;
    private readonly DispatcherTimer _animation = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private MediaElement? _media;   // o vídeo tocando
    private Slider? _seek;
    private TextBlock? _time;
    private TextBlock? _playGlyph;
    private bool _mediaPlaying;
    private bool _seeking;
    private readonly (int X, int Y)? _near;
    private object _source;
    private Func<string, int, string?>? _step;
    private PreviewContent? _content;
    private int _ticket;
    private int _page;
    private int _frame;
    private bool _placed;
    private bool _closed;

    private PreviewWindow(object source, (int X, int Y)? near)
        : base(AppInfo.Name)
    {
        _source = source;
        _near = near;
        Topmost = true;          // a lista de onde veio (o Explorer) continua com o foco, e por cima dela
        ShowActivated = false;   // as setas continuam andando na lista, e a janela acompanha
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ResizeMode = ResizeMode.CanResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 320;
        MinHeight = 200;
        Background = Theme.Window;
        Icon = Theme.AppIcon();

        _open1 = MakeButton("Abrir", OpenFile, accent: true);
        _open1.VerticalAlignment = VerticalAlignment.Center;
        _open1.ToolTip = "Enter";
        var previous = MakeButton("‹", () => TurnPage(-1), accent: false);
        var next = MakeButton("›", () => TurnPage(1), accent: false);
        previous.ToolTip = "Página anterior (↑ ou PgUp)";
        next.ToolTip = "Próxima página (↓ ou PgDn)";
        _pager.Children.Add(previous);
        _pager.Children.Add(_pageText);
        _pager.Children.Add(next);
        _pager.Visibility = Visibility.Collapsed;

        var header = new DockPanel { Margin = new Thickness(14, 0, 10, 0), Height = HeaderHeight, LastChildFill = true };
        DockPanel.SetDock(_open1, Dock.Right);
        DockPanel.SetDock(_pager, Dock.Right);
        header.Children.Add(_open1);
        header.Children.Add(_pager);
        header.Children.Add(_details);

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.Children.Add(header);
        Grid.SetRow(_body, 1);
        _root.Children.Add(_body);
        Content = _root;

        _animation.Tick += (_, _) => NextFrame();
        _clock.Tick += (_, _) => UpdateClock();
        PreviewKeyDown += OnKey;
        MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is not TextBox && _content?.Kind == PreviewKind.Image)
                OpenFile();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _animation.Stop();
            StopVideo();
            if (_open == this)
                _open = null;
        };
    }

    /// <summary>O arquivo mostrado (ou carregando) agora; null sem janela aberta.</summary>
    public static string? CurrentPath => _open?.Path;

    public string? Path { get; private set; }

    /// <summary>Termina quando o arquivo pedido por último acabou de carregar (para os testes).</summary>
    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal PreviewContent? Shown => _content;

    /// <summary>A página do PDF mostrada (a partir de 0).</summary>
    internal int Page => _page;

    internal static PreviewWindow? Current => _open;

    /// <summary>Abre o Visor (imagens) ou o programa padrão do Windows (o resto). Os testes trocam.</summary>
    internal static Action<string> OpenImage { get; set; } = EditorWindow.OpenFile;

    internal static Action<string> OpenWithWindows { get; set; } = path =>
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui abrir {path}", ex);
        }
    };

    /// <summary>Janela fora da tela, para os testes: nunca aparece nem pega o foco.</summary>
    internal static bool Offscreen { get; set; }

    public static bool IsOpenFor(object source) => _open is { } open && ReferenceEquals(open._source, source);

    /// <summary>
    /// Espaço: abre <paramref name="path"/>; se ele já está aberto, fecha. <paramref name="step"/> dá o vizinho na lista
    /// de quem abriu (← e → com a janela em foco); <paramref name="near"/>, um ponto no monitor em que ela aparece
    /// (sem ele, o do mouse).
    /// </summary>
    public static void Toggle(string path, object source, Func<string, int, string?>? step = null, (int X, int Y)? near = null)
    {
        if (_open is { } open && string.Equals(open.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            open.Close();
            return;
        }
        Show(path, source, step, near);
    }

    public static PreviewWindow Show(string path, object source, Func<string, int, string?>? step = null, (int X, int Y)? near = null)
    {
        var window = _open ??= new PreviewWindow(source, near);
        window._source = source;
        window._step = step;
        window.Load(path);
        return window;
    }

    /// <summary>A seleção de <paramref name="source"/> mudou: mostra o novo arquivo, se a janela é dela.</summary>
    public static void Follow(string? path, object source)
    {
        if (path is null || !IsOpenFor(source) || string.Equals(_open!.Path, path, StringComparison.OrdinalIgnoreCase))
            return;
        _open.Load(path);
    }

    public static void CloseFor(object source)
    {
        if (IsOpenFor(source))
            _open!.Close();
    }

    public static void CloseIfOpen() => _open?.Close();

    private void Load(string path)
    {
        Path = path;
        Title = $"{System.IO.Path.GetFileName(path.TrimEnd('\\'))} — {AppInfo.Name}";
        var ticket = ++_ticket;
        Loading = LoadAsync(path, ticket);
    }

    private async Task LoadAsync(string path, int ticket)
    {
        PreviewContent content;
        try
        {
            content = await FilePreview.LoadAsync(path, PdfWidth());
        }
        catch (Exception ex)
        {
            Log.Error($"Pré-visualização de {path}", ex);
            content = new PreviewContent(path, PreviewKind.Other, $"Não deu para mostrar: {ex.Message}");
        }
        // Volta à thread da janela: sem SynchronizationContext (uma thread STA crua, como nos testes), o await
        // continuaria numa thread do pool.
        await Dispatcher.InvokeAsync(() =>
        {
            if (!_closed && ticket == _ticket) // senão a pessoa já passou para outro arquivo
                Present(content);
        });
    }

    /// <summary>Largura em pixels para desenhar as páginas de PDF: cabem em ~85% da altura do monitor.</summary>
    private int PdfWidth()
    {
        var monitor = Monitor();
        return (int)(monitor.WorkArea.Height * 0.85 / Math.Sqrt(2));
    }

    private MonitorInfo Monitor()
    {
        var all = Displays.GetAll();
        var (x, y) = _near ?? Displays.CursorPosition();
        return Displays.At(all, x, y);
    }

    private void Present(PreviewContent content)
    {
        _content = content;
        _animation.Stop();
        StopVideo(); // solta o arquivo (senão a Lixeira e o Explorer não conseguem mexer nele)
        _page = 0;
        _details.Text = content.Details;
        _details.ToolTip = content.Path;
        _open1.Content = content.Kind == PreviewKind.Image ? $"Abrir no {AppInfo.Name}" : "Abrir";
        _pager.Visibility = content.Pdf is { Count: > 1 } ? Visibility.Visible : Visibility.Collapsed;
        UpdatePager();

        var monitor = Monitor();
        var s = monitor.Scale;
        double maxWidth = monitor.WorkArea.Width / s * 0.85, maxHeight = monitor.WorkArea.Height / s * 0.85 - HeaderHeight;
        double width, height;
        switch (content.Kind)
        {
            case PreviewKind.Text:
                _body.Child = new TextBox
                {
                    Text = content.Text,
                    IsReadOnly = true,
                    IsReadOnlyCaretVisible = false,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 13,
                    Background = TextBack,
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(12, 8, 12, 8),
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Focusable = true,
                };
                (width, height) = (Math.Min(900, maxWidth), Math.Min(640, maxHeight));
                break;
            case PreviewKind.Image or PreviewKind.Pdf when content.Picture is { } picture:
                var image = new Image { Source = picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                _body.Child = image;
                // Pixel por pixel (na escala do monitor) até caber em 85% da área de trabalho.
                double pictureWidth = picture.PixelWidth / s, pictureHeight = picture.PixelHeight / s;
                var fit = Math.Min(1, Math.Min(maxWidth / pictureWidth, maxHeight / pictureHeight));
                (width, height) = (Math.Max(MinWidth, pictureWidth * fit), Math.Max(MinHeight - HeaderHeight, pictureHeight * fit));
                if (content.Animation is { } animation)
                {
                    _frame = 0;
                    _animation.Interval = animation.Delays[0];
                    _animation.Start();
                }
                break;
            case PreviewKind.Video:
                _body.Child = VideoView(content);
                // O tamanho do vídeo (pixel por pixel na escala do monitor) até caber; sem ele, 16:9.
                double videoWidth = content.Video is { Width: > 0 } v ? v.Width / s : 960, videoHeight = content.Video is { Height: > 0 } h ? h.Height / s : 540;
                var scale = Math.Min(1, Math.Min(maxWidth / videoWidth, (maxHeight - VideoBarHeight) / videoHeight));
                (width, height) = (Math.Max(MinWidth, videoWidth * scale), Math.Max(MinHeight - HeaderHeight, videoHeight * scale + VideoBarHeight));
                break;
            default:
                _body.Child = OtherView(content);
                (width, height) = (480, 360);
                break;
        }
        Resize(width, height);
    }

    private const double VideoBarHeight = 40;

    /// <summary>
    /// O vídeo, em laço, com a barra de baixo: tocar e parar, a posição (arrastar pula) e o tempo. A miniatura do
    /// Explorer fica atrás até o vídeo abrir; se o Windows não conseguir tocar (formato sem codec, Windows N sem o
    /// Media Feature Pack), ela fica, com o motivo.
    /// </summary>
    private FrameworkElement VideoView(PreviewContent content)
    {
        var stage = new Grid { Background = Brushes.Black };
        if (content.Picture is { } poster)
        {
            var image = new Image { Source = poster, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            stage.Children.Add(image);
        }
        var media = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            Stretch = Stretch.Uniform,
            ScrubbingEnabled = true,
            Volume = 0.8,
            Opacity = 0, // aparece quando abrir (a miniatura fica por baixo até lá)
        };
        var problem = new TextBlock
        {
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x10, 0x10, 0x10)),
            Padding = new Thickness(10, 6, 10, 6),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16),
            Visibility = Visibility.Collapsed,
        };
        stage.Children.Add(media);
        stage.Children.Add(problem);
        stage.MouseLeftButtonUp += (_, _) => ToggleVideo();

        _playGlyph = new TextBlock { Text = "\uE769", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 };
        var play = MakeButton("", ToggleVideo, accent: false);
        play.Content = _playGlyph;
        play.ToolTip = "Tocar ou parar (K ou clique no vídeo)";
        play.VerticalAlignment = VerticalAlignment.Center;
        _time = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0), FontSize = 12, Foreground = Theme.Dim, MinWidth = 90, TextAlignment = TextAlignment.Right };
        _seek = new Slider { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), IsMoveToPointEnabled = true };
        _seek.PreviewMouseLeftButtonDown += (_, _) => _seeking = true;
        _seek.PreviewMouseLeftButtonUp += (_, _) =>
        {
            _seeking = false;
            SeekTo(TimeSpan.FromSeconds(_seek.Value));
        };
        _seek.ValueChanged += (_, _) =>
        {
            if (_seeking)
                SeekTo(TimeSpan.FromSeconds(_seek.Value));
        };
        var bar = new DockPanel { Height = VideoBarHeight, Margin = new Thickness(10, 0, 12, 0) };
        DockPanel.SetDock(play, Dock.Left);
        DockPanel.SetDock(_time, Dock.Right);
        bar.Children.Add(play);
        bar.Children.Add(_time);
        bar.Children.Add(_seek);

        media.MediaOpened += (_, _) =>
        {
            media.Opacity = 1;
            if (media.NaturalDuration.HasTimeSpan)
                _seek.Maximum = Math.Max(0.1, media.NaturalDuration.TimeSpan.TotalSeconds);
            UpdateClock();
        };
        media.MediaEnded += (_, _) =>
        {
            media.Position = TimeSpan.Zero; // em laço, como o Quick Look
            media.Play();
        };
        media.MediaFailed += (_, e) =>
        {
            Log.Warn($"Pré-visualização: não deu para tocar {content.Path}: {e.ErrorException?.Message}");
            problem.Text = $"Não deu para tocar o vídeo aqui ({e.ErrorException?.Message ?? "formato não suportado"}). Enter abre no programa padrão.";
            problem.Visibility = Visibility.Visible;
            _mediaPlaying = false;
            _clock.Stop();
        };
        _media = media;
        media.Source = new Uri(content.Path);
        media.Play();
        _mediaPlaying = true;
        _clock.Start();

        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        layout.Children.Add(bar);
        layout.Children.Add(stage);
        return layout;
    }

    /// <summary>Tocando o vídeo (para os testes).</summary>
    internal bool VideoPlaying => _media is not null && _mediaPlaying;

    internal void ToggleVideo()
    {
        if (_media is not { } media)
            return;
        if (_mediaPlaying)
            media.Pause();
        else
            media.Play();
        _mediaPlaying = !_mediaPlaying;
        if (_playGlyph is not null)
            _playGlyph.Text = _mediaPlaying ? "\uE769" : "\uE768";
    }

    private void SeekTo(TimeSpan position)
    {
        if (_media is not { } media)
            return;
        media.Position = position;
        UpdateClock();
    }

    private void SeekBy(double seconds)
    {
        if (_media is not { } media)
            return;
        var max = media.NaturalDuration.HasTimeSpan ? media.NaturalDuration.TimeSpan : TimeSpan.MaxValue;
        var target = media.Position + TimeSpan.FromSeconds(seconds);
        SeekTo(target < TimeSpan.Zero ? TimeSpan.Zero : target > max ? max : target);
    }

    private void UpdateClock()
    {
        if (_media is not { } media || _time is null || _seek is null)
            return;
        var position = media.Position;
        var total = media.NaturalDuration.HasTimeSpan ? media.NaturalDuration.TimeSpan : _content?.Video?.Duration ?? TimeSpan.Zero;
        _time.Text = $"{VideoFiles.Clock(position)} / {VideoFiles.Clock(total)}";
        if (!_seeking)
            _seek.Value = Math.Min(_seek.Maximum, position.TotalSeconds);
    }

    private void StopVideo()
    {
        _clock.Stop();
        if (_media is { } media)
        {
            media.Stop();
            media.Close();
            media.Source = null;
        }
        _media = null;
        _seek = null;
        _time = null;
        _playGlyph = null;
        _mediaPlaying = false;
        _seeking = false;
    }

    private static FrameworkElement OtherView(PreviewContent content)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        if (content.Picture is { } picture)
        {
            var image = new Image { Source = picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = 256, MaxHeight = 256 };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            panel.Children.Add(image);
        }
        panel.Children.Add(new TextBlock
        {
            Text = System.IO.Path.GetFileName(content.Path.TrimEnd('\\')),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 14, 0, 4),
            MaxWidth = 420,
        });
        panel.Children.Add(new TextBlock
        {
            Text = content.Details,
            Foreground = Theme.Dim,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 420,
        });
        return panel;
    }

    /// <summary>
    /// Tamanho do conteúdo em DIPs. A primeira vez, centraliza no monitor; depois (outro arquivo), mantém o meio da
    /// janela onde estava, como o Quick Look.
    /// </summary>
    private void Resize(double width, double height)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.Rect32 before = default;
        var hadWindow = _placed && hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out before);
        _body.Width = width;
        _body.Height = height;
        SizeToContent = SizeToContent.WidthAndHeight;
        if (!IsVisible)
        {
            if (Offscreen)
            {
                // -32000 é onde o Windows põe as janelas minimizadas: lá a janela ficava sem tamanho.
                Left = -20000;
                Top = -20000;
            }
            else
            {
                SourceInitialized += (_, _) => Place(null);
            }
            Show();
        }
        UpdateLayout();
        if (!Offscreen)
            Place(hadWindow ? before : null);
        // Depois de posta, a janela é redimensionável e o conteúdo acompanha: o tamanho calculado fica fixo na janela.
        var (finalWidth, finalHeight) = (ActualWidth, ActualHeight);
        SizeToContent = SizeToContent.Manual;
        if (finalWidth > 0 && finalHeight > 0)
        {
            Width = finalWidth;
            Height = finalHeight;
        }
        _body.ClearValue(WidthProperty);
        _body.ClearValue(HeightProperty);
    }

    private void Place(NativeMethods.Rect32? previous)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var rect))
            return;
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        var area = Monitor().WorkArea;
        int centerX, centerY;
        if (previous is { } p)
            (centerX, centerY) = ((p.Left + p.Right) / 2, (p.Top + p.Bottom) / 2);
        else
            (centerX, centerY) = (area.X + area.Width / 2, area.Y + area.Height / 2);
        var x = Math.Clamp(centerX - width / 2, area.X, Math.Max(area.X, area.X + area.Width - width));
        var y = Math.Clamp(centerY - height / 2, area.Y, Math.Max(area.Y, area.Y + area.Height - height));
        NativeWindow.MoveTo(hwnd, x, y);
        _placed = true;
    }

    private void NextFrame()
    {
        if (_content?.Animation is not { } animation || _body.Child is not Image image)
            return;
        _frame = (_frame + 1) % animation.Count;
        image.Source = animation.Bitmap(_frame);
        _animation.Interval = animation.Delays[_frame];
    }

    private void TurnPage(int delta)
    {
        if (_content?.Pdf is not { } pdf || _body.Child is not Image image)
            return;
        var page = Math.Clamp(_page + delta, 0, pdf.Count - 1);
        if (page == _page)
            return;
        _page = page;
        UpdatePager();
        PageLoading = ShowPage(pdf, image, page, _ticket);
    }

    /// <summary>Termina quando a última página pedida foi desenhada (para os testes).</summary>
    internal Task PageLoading { get; private set; } = Task.CompletedTask;

    /// <summary>O que a janela mostra agora (a imagem, a página do PDF ou a miniatura).</summary>
    internal System.Windows.Media.Imaging.BitmapSource? Picture => (_body.Child as Image)?.Source as System.Windows.Media.Imaging.BitmapSource;

    private async Task ShowPage(PdfPages pdf, Image image, int page, int ticket)
    {
        try
        {
            var picture = await pdf.RenderAsync(page, PdfWidth());
            await Dispatcher.InvokeAsync(() =>
            {
                if (!_closed && ticket == _ticket && _page == page)
                    image.Source = picture;
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"Página {page + 1} de {Path}: {ex.Message}");
        }
    }

    private void UpdatePager()
    {
        if (_content?.Pdf is { } pdf)
            _pageText.Text = $"{_page + 1} de {pdf.Count}";
    }

    private void OpenFile()
    {
        // Durante o carregamento de outro arquivo, o conteúdo ainda é o anterior: abrir esperaria o tipo errado.
        if (_content is not { } content || !string.Equals(content.Path, Path, StringComparison.OrdinalIgnoreCase))
            return;
        Close();
        if (content.Kind == PreviewKind.Image)
            OpenImage(content.Path);
        else
            OpenWithWindows(content.Path);
    }

    /// <summary>Teclas com a janela em foco (a pessoa clicou nela). Com o foco no Explorer, quem cuida é o <see cref="ExplorerSpace"/>.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox && Keyboard.Modifiers != ModifierKeys.None)
            return; // Ctrl+C, Ctrl+A no texto
        if (HandleKey(e.Key == Key.System ? e.SystemKey : e.Key))
            e.Handled = true;
    }

    /// <summary>As teclas da janela; os testes chamam direto, sem entrada do Windows.</summary>
    internal bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Space or Key.Escape:
                Close();
                break;
            case Key.Enter:
                OpenFile();
                break;
            case Key.K when _media is not null:
                ToggleVideo();
                break;
            case Key.PageUp:
                TurnPage(-1);
                break;
            case Key.PageDown:
                TurnPage(1);
                break;
            case Key.Up or Key.Down when _content?.Kind != PreviewKind.Text:
                TurnPage(key == Key.Up ? -1 : 1);
                break;
            case Key.Left or Key.Right when _step is not null && Path is not null:
                // Quem abriu pode já ter trocado (a lista seleciona a vizinha e chama o Follow).
                if (_step(Path, key == Key.Left ? -1 : 1) is { } other && !string.Equals(other, Path, StringComparison.OrdinalIgnoreCase))
                    Load(other);
                break;
            case Key.Left or Key.Right when _media is not null:
                SeekBy(key == Key.Left ? -5 : 5);
                break;
            case Key.Left or Key.Right when _content?.Kind != PreviewKind.Text:
                TurnPage(key == Key.Left ? -1 : 1);
                break;
            default:
                return false;
        }
        return true;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
