using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Capture;
using Visor.Editor;
using Visor.Infrastructure;
using Visor.Native;

namespace Visor.Output;

/// <summary>
/// Miniatura no canto da tela depois de cada captura. Clique abre o editor; arrastar solta
/// o PNG em outro app (WhatsApp, Chrome, Explorer). Some sozinha depois de alguns segundos
/// (ou fica até ser usada, se configurado); com o mouse em cima, espera.
/// </summary>
internal partial class ThumbnailWindow : Window
{
    private const double MaxPictureWidth = 240;
    private const double MaxPictureHeight = 160;
    private const double ScreenGap = 4; // DIPs entre a sombra e a borda da área de trabalho

    private static ThumbnailWindow? _current;

    private readonly BitmapSource _bitmap;
    private readonly byte[] _png;
    private readonly MonitorInfo _monitor;
    private readonly PixelRect _origin; // onde a captura estava na tela (para fixar no mesmo lugar)
    private readonly DispatcherTimer _timer;
    private readonly bool _stays; // fica até ser usada: sem o timer
    private readonly bool _recording; // uma gravação (GIF ou MP4): a imagem é só o primeiro quadro, o que vale é o arquivo
    private string? _path;
    private Point? _pressedAt;
    private bool _closing;
    private bool _dragging; // arrastando para outro app
    private bool _asking; // o "Salvar como" está aberto: não some enquanto isso
    private (BitmapSource Clean, PointerShot Shot, bool InFile)? _pointer; // o ponteiro gravado: vai para o editor

    /// <param name="seconds">Quanto fica na tela; null = até ser usada (arrastada, aberta ou fechada).</param>
    private ThumbnailWindow(BitmapSource bitmap, byte[] png, string? path, PixelRect origin, int? seconds, MonitorInfo monitor, string? recording = null)
    {
        InitializeComponent();
        _recording = recording is not null;
        _bitmap = bitmap;
        _png = png;
        _path = path;
        _origin = origin;
        _monitor = monitor;

        // Cabe em 240×160 DIPs sem ampliar prints pequenos.
        var width = bitmap.PixelWidth / monitor.Scale;
        var height = bitmap.PixelHeight / monitor.Scale;
        var fit = Math.Min(1, Math.Min(MaxPictureWidth / width, MaxPictureHeight / height));
        Picture.Width = Math.Max(1, Math.Round(width * fit));
        Picture.Height = Math.Max(1, Math.Round(height * fit));
        Picture.Background = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(Picture, BitmapScalingMode.HighQuality);
        SizeText.Text = recording ?? $"{bitmap.PixelWidth} × {bitmap.PixelHeight}";
        if (_recording)
        {
            // Fixar o primeiro quadro não faz sentido; "Salvar como" copia o arquivo.
            PinButton.Visibility = Visibility.Collapsed;
            SaveAsButton.ToolTip = "Salvar uma cópia como…";
        }

        _stays = seconds is null;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(1, seconds ?? 1)) };
        _timer.Tick += (_, _) => FadeOut();

        SourceInitialized += (_, _) => NativeWindow.MakeFloating(Handle);
        ((FrameworkElement)Content).RenderTransform = _slide;
        Loaded += (_, _) => PlaceAndFadeIn();
        Closed += (_, _) =>
        {
            _timer.Stop();
            if (_current == this)
                _current = null;
        };
        MouseEnter += (_, _) =>
        {
            _timer.Stop();
            Controls.Visibility = Visibility.Visible;
        };
        MouseLeave += (_, _) =>
        {
            Controls.Visibility = Visibility.Collapsed;
            // O WPF manda MouseLeave quando o arrasto começa: o timer fecharia a miniatura no meio dele.
            if (!_closing && !_asking && !_dragging)
                StartTimer();
        };

        Card.MouseLeftButtonDown += OnCardDown;
        Card.MouseMove += OnCardMove;
        Card.MouseLeftButtonUp += OnCardUp;
        WireButton(CloseButton, FadeOut);
        WireButton(PinButton, () =>
        {
            PinWindow.Open(_bitmap, _origin);
            FadeOut();
        });
        WireButton(FolderButton, () =>
        {
            CaptureOutput.RevealInExplorer(EnsureFile());
            FadeOut();
        });
        WireButton(SaveAsButton, SaveAs);
    }

    private void StartTimer()
    {
        // Fechada no meio do "Salvar como" ou do arrasto (outra captura chegou), o timer ligado de novo
        // seguraria a janela e a imagem na memória para sempre.
        if (!_stays && !_closing)
            _timer.Start();
    }

    /// <summary>Grava uma cópia onde a pessoa escolher (PNG ou JPEG); a captura na pasta fica como está.</summary>
    private void SaveAs()
    {
        if (_recording)
        {
            SaveRecordingAs();
            return;
        }
        _asking = true;
        _timer.Stop();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Salvar captura como",
            Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg",
            FilterIndex = (_path is not null ? ImageFiles.IsJpeg(_path) : CaptureOutput.Extension == ".jpg") ? 2 : 1,
            FileName = _path is not null ? Path.GetFileNameWithoutExtension(_path) : CaptureOutput.NewName(),
            InitialDirectory = _path is not null ? Path.GetDirectoryName(_path) : CaptureFolders.ForDialog(EditorWindow.SaveFolder),
            AddExtension = true,
        };
        bool saved;
        try
        {
            saved = dialog.ShowDialog() == true;
            if (saved)
            {
                var target = ImageFiles.CanSave(dialog.FileName) ? dialog.FileName : Path.ChangeExtension(dialog.FileName, ".png");
                // O diálogo perguntou sobre o nome digitado; com a extensão trocada, o novo nome pode já existir.
                if (!string.Equals(target, dialog.FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(target)
                    && DarkMessage.Ask(this, "Substituir o arquivo?", Path.GetFileName(target),
                        "O Windows não grava nesse formato, então a imagem sai em PNG, e esse arquivo já existe.",
                        MessageBoxResult.Cancel, destructive: true, ("Substituir", MessageBoxResult.Yes), ("Cancelar", MessageBoxResult.Cancel)) != MessageBoxResult.Yes)
                {
                    saved = false;
                }
                else
                {
                    // PNG já pronto; JPEG, BMP e TIFF no formato deles (antes um "print.bmp" saía PNG com outro nome).
                    var png = string.Equals(Path.GetExtension(target), ".png", StringComparison.OrdinalIgnoreCase);
                    SafeFile.WriteAllBytes(target, png ? _png : ImageFiles.Encode(_bitmap, target, quality: CaptureOutput.JpegQuality));
                    Log.Info($"Miniatura salva como {target}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar a captura pela miniatura", ex);
            DarkMessage.Tell(this, "Não deu para salvar", ex.Message);
            saved = false;
        }
        finally
        {
            _asking = false;
        }
        if (saved)
            FadeOut();
        else if (!IsMouseOver)
            StartTimer();
    }

    /// <summary>A gravação: uma cópia do arquivo (GIF ou MP4) onde a pessoa escolher.</summary>
    private void SaveRecordingAs()
    {
        var extension = Path.GetExtension(_path!);
        var kind = extension.TrimStart('.').ToUpperInvariant();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Salvar gravação como",
            Filter = $"{kind} (*{extension})|*{extension}",
            FileName = Path.GetFileNameWithoutExtension(_path),
            InitialDirectory = Path.GetDirectoryName(_path),
            AddExtension = true,
        };
        _asking = true;
        _timer.Stop();
        var saved = false;
        try
        {
            if (dialog.ShowDialog() == true && dialog.FileName is { Length: > 0 } target
                && !string.Equals(Path.GetFullPath(target), Path.GetFullPath(_path!), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(_path!, target, overwrite: true); // o diálogo já perguntou se substitui
                Log.Info($"Gravação salva como {target}");
                saved = true;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar a gravação pela miniatura", ex);
            DarkMessage.Tell(this, "Não deu para salvar", ex.Message);
        }
        finally
        {
            _asking = false;
        }
        if (saved)
            FadeOut();
        else if (!IsMouseOver)
            StartTimer();
    }

    /// <summary>Clique na miniatura de uma gravação: o GIF abre no Visor (ele toca), o vídeo no programa padrão do Windows.</summary>
    internal static Action<string> OpenRecording { get; set; } = path =>
    {
        if (ImageFiles.IsImage(path))
        {
            EditorWindow.OpenFile(path);
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Não deu para abrir {path}", ex);
        }
    };

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Mostra a miniatura de uma captura, substituindo a anterior.</summary>
    /// <param name="seconds">Quanto fica na tela; null = até ser usada.</param>
    /// <param name="pointer">
    /// O ponteiro do mouse gravado na captura: a captura sem ele, o ponteiro e se <paramref name="bitmap"/> já está
    /// com ele. Clicar abre o editor com a captura sem o ponteiro e o ponteiro como anotação (Ctrl+M liga e desliga).
    /// </param>
    public static void ShowFor(BitmapSource bitmap, byte[] png, string? path, PixelRect origin, int? seconds, MonitorInfo monitor,
        (BitmapSource Clean, PointerShot Shot, bool InFile)? pointer = null)
    {
        _current?.CloseNow();
        _current = new ThumbnailWindow(bitmap, png, path, origin, seconds, monitor) { _pointer = pointer };
        _current.Show();
    }

    /// <summary>A miniatura de uma gravação: o primeiro quadro, e arrastar ou abrir usa o arquivo.</summary>
    /// <param name="caption">O que aparece embaixo ("GIF · 0:12 · 3,4 MB").</param>
    public static void ShowForRecording(BitmapSource poster, string path, string caption, PixelRect origin, int? seconds, MonitorInfo monitor)
    {
        _current?.CloseNow();
        _current = new ThumbnailWindow(poster, [], path, origin, seconds, monitor, caption);
        _current.Show();
    }

    /// <summary>Só para imagens de demonstração: a miniatura sem ir para a tela (nunca passa pelo Show).</summary>
    internal static ThumbnailWindow CreateDetached(BitmapSource bitmap, MonitorInfo monitor, string? recording = null) =>
        new(bitmap, [], null, default, null, monitor, recording);

    private void PlaceAndFadeIn()
    {
        // ActualWidth está em DIPs; no monitor de destino, cada DIP vale Scale pixels.
        var s = _monitor.Scale;
        var width = (int)Math.Ceiling(ActualWidth * s);
        var height = (int)Math.Ceiling(ActualHeight * s);
        var gap = (int)Math.Round(ScreenGap * s);
        NativeWindow.MoveTo(Handle, _monitor.WorkArea.Right - width - gap, _monitor.WorkArea.Bottom - height - gap);
        // Entra deslizando da direita, como as notificações do Windows.
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        StartTimer();
    }

    private readonly TranslateTransform _slide = new();

    private void OnCardDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(this);
        Card.CaptureMouse();
        e.Handled = true;
    }

    private void OnCardMove(object sender, MouseEventArgs e)
    {
        if (_pressedAt is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var moved = e.GetPosition(this) - start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _pressedAt = null;
        Card.ReleaseMouseCapture();
        _timer.Stop();
        // Só cópia: "mover" deixaria o Explorer tirar o arquivo da pasta de capturas.
        var data = new DataObject(DataFormats.FileDrop, new[] { EnsureFile() });
        DragDropEffects effect;
        _dragging = true;
        try
        {
            effect = DragDrop.DoDragDrop(Card, data, DragDropEffects.Copy);
        }
        finally
        {
            _dragging = false;
        }
        Log.Info($"Miniatura arrastada ({effect})");
        if (effect != DragDropEffects.None)
            FadeOut();
        else if (!IsMouseOver)
            StartTimer();
    }

    private void OnCardUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedAt is null)
            return;
        _pressedAt = null;
        Card.ReleaseMouseCapture();
        e.Handled = true;
        if (_recording)
            OpenRecording(_path!);
        else if (_pointer is var (clean, shot, inFile))
            EditorWindow.Open(clean, _path, shot, inFile);
        else
            EditorWindow.Open(_bitmap, _path);
        FadeOut();
    }

    /// <summary>Arrastar e abrir precisam de um arquivo; se o salvamento estiver desligado, vai para %TEMP%.</summary>
    private string EnsureFile()
    {
        if (_path is not null && File.Exists(_path))
            return _path;
        _path = CaptureOutput.SaveFile(_bitmap, TempCaptures.Folder, _png);
        return _path;
    }

    private void FadeOut()
    {
        if (_closing)
            return;
        _closing = true;
        _timer.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => Close();
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(28, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
        BeginAnimation(OpacityProperty, fade);
    }

    private void CloseNow()
    {
        _closing = true;
        Close();
    }

    private static void WireButton(UIElement button, Action action)
    {
        // Consome o clique para ele não virar arrastar/abrir no cartão.
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            action();
        };
    }
}
