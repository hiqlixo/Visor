using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Captura.Capture;
using Captura.Infrastructure;
using Captura.Native;
using static Captura.Native.NativeMethods;

namespace Captura.Scrolling;

/// <summary>
/// Captura com rolagem: uma moldura em volta da região, um painel com o andamento e um timer
/// que copia a região a cada 80 ms e costura. A pessoa rola com a roda do mouse, ou liga a
/// rolagem automática (as decisões ficam no <see cref="AutoScrollPilot"/>), que gira a roda até a
/// página parar e então conclui sozinha. A moldura e o painel ficam fora das capturas, então podem
/// até ficar por cima da região.
/// </summary>
internal sealed class ScrollCaptureSession
{
    private const int TickMilliseconds = 80;
    private const int MouseTolerance = 8;          // px que o cursor pode tremer sem parar a rolagem automática
    private const int HotkeyFinish = 0xB001;
    private const int HotkeyCancel = 0xB002;
    private const uint VkReturn = 0x0D;
    private const uint VkEscape = 0x1B;

    private readonly PixelRect _region;
    private readonly ScrollStitcher _stitcher;
    private readonly DispatcherTimer _timer;
    private readonly TaskCompletionSource<ScrollResult?> _result = new();
    private readonly Window _frame;
    private readonly ScrollPanel _panel;
    private readonly HwndSource _keys;
    private bool _done;
    private AutoScrollPilot? _pilot; // ligado = rolagem automática
    private (int X, int Y) _autoCursor;
    private IntPtr _autoForeground;

    private ScrollCaptureSession(PixelRect region, MonitorInfo monitor)
    {
        _region = region;
        _stitcher = new ScrollStitcher(region.Width, region.Height, Grab(region));
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TickMilliseconds) };
        _timer.Tick += (_, _) => OnTick();
        _frame = CreateFrame(region, monitor);
        _panel = new ScrollPanel();
        _panel.FinishRequested += Finish;
        _panel.CancelRequested += Cancel;
        _panel.AutoRequested += ToggleAuto;
        _panel.Loaded += (_, _) => _panel.PlaceNear(region, monitor);

        // Enter conclui e Esc cancela de qualquer lugar, só enquanto a captura dura.
        _keys = new HwndSource(new HwndSourceParameters("CapturaRolagem") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _keys.AddHook(OnHotkey);
        RegisterHotKey(_keys.Handle, HotkeyFinish, 0x4000, VkReturn);
        RegisterHotKey(_keys.Handle, HotkeyCancel, 0x4000, VkEscape);
    }

    /// <summary>A captura em andamento, se houver (o atalho de novo conclui).</summary>
    public static ScrollCaptureSession? Current { get; private set; }

    /// <summary>Roda a captura na região; devolve a imagem costurada ou null se cancelada.</summary>
    public static Task<ScrollResult?> RunAsync(PixelRect region)
    {
        var session = new ScrollCaptureSession(region, Displays.At(Displays.GetAll(), region.X, region.Y));
        Current = session;
        session._frame.Show();
        session._panel.Show();
        session._panel.Update(session._stitcher.Height, "Role para baixo com a roda do mouse, devagar");
        session._timer.Start();
        Log.Info($"Captura com rolagem iniciada em {region}");
        return session._result.Task;
    }

    public void Finish()
    {
        if (_done)
            return;
        var pixels = _stitcher.Compose(out var width, out var height);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        image.Freeze();
        var (left, right) = _stitcher.Columns;
        Log.Info($"Captura com rolagem concluída: {width}x{height} (colunas {left}–{right} de {_region.Width}, fixas {_stitcher.Fixed})");
        End(new ScrollResult(image, left));
    }

    public void Cancel()
    {
        if (_done)
            return;
        Log.Info("Captura com rolagem cancelada");
        End(null);
    }

    private void End(ScrollResult? result)
    {
        _done = true;
        _timer.Stop();
        UnregisterHotKey(_keys.Handle, HotkeyFinish);
        UnregisterHotKey(_keys.Handle, HotkeyCancel);
        _keys.Dispose();
        _frame.Close();
        _panel.Close();
        Current = null;
        _result.TrySetResult(result);
    }

    private IntPtr OnHotkey(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotkey = 0x0312;
        if (msg != WmHotkey)
            return IntPtr.Zero;
        handled = true;
        if (wParam.ToInt32() == HotkeyFinish)
            Finish();
        else if (wParam.ToInt32() == HotkeyCancel)
            Cancel();
        return IntPtr.Zero;
    }

    private void OnTick()
    {
        if (_done)
            return;
        if (_pilot is not null && !AutoStillAllowed())
            return;

        StitchOutcome outcome;
        try
        {
            outcome = _stitcher.Add(Grab(_region));
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao copiar a região durante a rolagem", ex);
            return;
        }

        var auto = _pilot is not null;
        switch (outcome)
        {
            case StitchOutcome.Added:
                _panel.Update(_stitcher.Height, auto ? "Rolando sozinho… mexa o mouse para parar" : "Continue rolando; Enter conclui");
                break;
            case StitchOutcome.ScrolledBack:
                _panel.Update(_stitcher.Height, auto ? "Rolando sozinho…" : "Rolou para cima: desça de novo para continuar");
                break;
            case StitchOutcome.Lost:
                _panel.Update(_stitcher.Height, auto ? "Perdeu o encaixe: voltando um pouco…" : "Rolou rápido demais: volte um pouco para cima");
                break;
            case StitchOutcome.Full:
                _panel.Update(_stitcher.Height, "Chegou à altura máxima");
                Finish();
                return;
        }

        if (_pilot is not { } pilot)
            return;
        var step = pilot.Step(outcome, outcome == StitchOutcome.Added ? _stitcher.LastShift : 0, _stitcher.BandHeight);
        switch (step.Action)
        {
            case PilotAction.WheelDown:
                SendWheel(-step.Delta);
                break;
            case PilotAction.WheelUp:
                SendWheel(step.Delta);
                break;
            case PilotAction.Finish:
                // A página parou de rolar: chegou ao fim. Quem ligou a rolagem automática quer o resultado.
                Log.Info("Rolagem automática chegou ao fim da página");
                Finish();
                break;
            case PilotAction.Stop:
                StopAuto(step.Message!);
                break;
        }
    }

    private void ToggleAuto()
    {
        if (_pilot is not null)
        {
            StopAuto("Rolagem automática parada");
            return;
        }
        // O cursor fica dentro da região (a roda vai para a janela sob ele), longe do meio para
        // não acender efeitos de passar o mouse no conteúdo principal.
        _autoCursor = (_region.X + _region.Width * 3 / 4, _region.Y + _region.Height / 2);
        SetCursorPos(_autoCursor.X, _autoCursor.Y);
        _autoForeground = GetForegroundWindow();
        _pilot = new AutoScrollPilot(_stitcher.BandHeight);
        _panel.SetAuto(true);
        _panel.Update(_stitcher.Height, "Rolando sozinho… mexa o mouse para parar");
        Log.Info("Rolagem automática ligada");
    }

    private void StopAuto(string message)
    {
        _pilot = null;
        _panel.SetAuto(false);
        _panel.Update(_stitcher.Height, message);
        Log.Info($"Rolagem automática parada: {message}");
    }

    /// <summary>
    /// Copia a região sem o CAPTUREBLT: no laço de 80 ms ele faz o cursor piscar e deixa a cópia
    /// mais lenta, e a página que rola não é janela em camadas.
    /// </summary>
    private static byte[] Grab(PixelRect region) => ScreenCapture.Grab(region, layered: false);

    /// <summary>A rolagem automática para se a pessoa mexer o mouse ou trocar de janela.</summary>
    private bool AutoStillAllowed()
    {
        GetCursorPos(out var cursor);
        if (Math.Abs(cursor.X - _autoCursor.X) > MouseTolerance || Math.Abs(cursor.Y - _autoCursor.Y) > MouseTolerance)
        {
            StopAuto("Você mexeu o mouse: rolagem automática parada");
            return false;
        }
        if (GetForegroundWindow() != _autoForeground)
        {
            StopAuto("Outra janela ficou na frente: rolagem automática parada");
            return false;
        }
        return true;
    }

    /// <summary>Gira a roda: negativo desce a página, positivo sobe (120 = um "clique").</summary>
    private static void SendWheel(int delta)
    {
        var input = new Input { Type = InputMouse, Mouse = new MouseInput { MouseData = delta, Flags = MouseEventWheel } };
        SendInput(1, [input], Marshal.SizeOf<Input>());
    }

    /// <summary>Moldura azul por fora da região, que não pega cliques nem aparece nas capturas.</summary>
    private static Window CreateFrame(PixelRect region, MonitorInfo monitor)
    {
        var inset = (int)Math.Ceiling(3 * monitor.Scale);
        var frame = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)), BorderThickness = new Thickness(2) },
        };
        var bounds = new PixelRect(region.X - inset, region.Y - inset, region.Width + 2 * inset, region.Height + 2 * inset);
        frame.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(frame).Handle;
            NativeWindow.MakeFloating(hwnd, clickThrough: true);
            NativeWindow.SetBounds(hwnd, bounds);
        };
        // Criada no monitor principal e posta num de outra escala, o WPF a redimensiona pela razão das escalas
        // (a borda ia parar centenas de pixels fora da região); põe de volta, como a seleção faz.
        frame.DpiChanged += (_, _) => frame.Dispatcher.InvokeAsync(
            () => NativeWindow.SetBounds(new WindowInteropHelper(frame).Handle, bounds), System.Windows.Threading.DispatcherPriority.Background);
        return frame;
    }
}

/// <summary>
/// A imagem costurada e quantas colunas da região ficaram de fora à esquerda (a barra de abas parada do
/// Chrome, por exemplo): a imagem começa em região.X + Left na tela, e é ali que a fixada aparece.
/// </summary>
internal sealed record ScrollResult(BitmapSource Image, int Left);

/// <summary>Painel flutuante da captura com rolagem: altura até agora, dica e botões.</summary>
internal sealed class ScrollPanel : Window
{
    private static readonly Brush ButtonBackground = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Accent = Frozen(Color.FromRgb(0x3B, 0x82, 0xF6));
    private readonly TextBlock _height;
    private readonly TextBlock _status;
    private readonly TextBlock _autoLabel;

    public ScrollPanel()
    {
        Title = $"{AppInfo.Name} - rolagem";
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

        _height = new TextBlock { Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _status = new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), Width = 270, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        _autoLabel = new TextBlock { Text = "Rolar sozinho", Foreground = Brushes.White };
        var autoButton = MakeButton(_autoLabel, () => AutoRequested?.Invoke());
        var finishButton = MakeButton(new TextBlock { Text = "Concluir (Enter)", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold }, () => FinishRequested?.Invoke());
        finishButton.Background = Accent;
        var cancelButton = MakeButton(new TextBlock { Text = "Cancelar (Esc)", Foreground = Brushes.White }, () => CancelRequested?.Invoke());

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_height);
        row.Children.Add(_status);
        row.Children.Add(autoButton);
        row.Children.Add(finishButton);
        row.Children.Add(cancelButton);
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
        // Clicar nos botões não tira o foco da janela que está rolando, e o painel não sai nos prints.
        SourceInitialized += (_, _) => NativeWindow.MakeFloating(new WindowInteropHelper(this).Handle);
    }

    public event Action? FinishRequested;

    public event Action? CancelRequested;

    public event Action? AutoRequested;

    public void Update(int height, string status)
    {
        _height.Text = $"{height:N0} px";
        _status.Text = status;
    }

    public void SetAuto(bool running) => _autoLabel.Text = running ? "Parar" : "Rolar sozinho";

    /// <summary>Abaixo da região; sem espaço, acima; sem espaço de novo, no pé da região.</summary>
    public void PlaceNear(PixelRect region, MonitorInfo monitor)
    {
        var s = monitor.Scale;
        var width = (int)Math.Ceiling(ActualWidth * s);
        var height = (int)Math.Ceiling(ActualHeight * s);
        var work = monitor.WorkArea;
        var x = Math.Clamp(region.X + (region.Width - width) / 2, work.X, Math.Max(work.X, work.Right - width));
        var y = region.Bottom + 4 + height <= work.Bottom ? region.Bottom + 4
            : region.Y - 4 - height >= work.Y ? region.Y - 4 - height
            : region.Bottom - height - 12;
        NativeWindow.MoveTo(new WindowInteropHelper(this).Handle, x, y);
    }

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
