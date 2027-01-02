using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Annotating;
using Visor.Editor;
using Visor.Infrastructure;
using Visor.Native;
using Visor.Output;

namespace Visor.Board;

/// <summary>
/// O quadro branco (pedido de 27/11/2026, "tipo tldraw"): um quadro sem bordas para desenhar, escrever, pôr notas e
/// colar capturas. Grava sozinho no arquivo .quadro (na pasta "Quadros" dentro da pasta das capturas) a cada mudança;
/// "Novo quadro" começa outro arquivo, sem perder o anterior. Só uma janela do quadro fica aberta por vez.
/// </summary>
public partial class BoardWindow : Window
{
    private static readonly Color BarColor = Ui.Palette.Bar;

    /// <summary>As cores da barra: as do editor, com o preto primeiro (o fundo do quadro é claro).</summary>
    internal static readonly Color[] Palette =
    [
        Color.FromRgb(0x21, 0x21, 0x21), Color.FromRgb(0xE5, 0x39, 0x35), Color.FromRgb(0xFB, 0x8C, 0x00), Color.FromRgb(0xFD, 0xD8, 0x35),
        Color.FromRgb(0x43, 0xA0, 0x47), Color.FromRgb(0x1E, 0x88, 0xE5), Color.FromRgb(0x8E, 0x24, 0xAA), Color.FromRgb(0xFF, 0xFF, 0xFF),
    ];

    private readonly DispatcherTimer _autosave;
    private string _path;
    private int _savedVersion;
    private BoardView _savedView;
    private Task<bool> _saving = Task.FromResult(true);
    private TextBox? _typing;              // a caixa aberta: a da nota ou a do texto (a de _text)
    private Annotating.TypingBox? _text;   // a caixa do texto, a mesma do editor (alças, estilo)
    private int? _typingIndex;
    private TextStyleBar _textBar = null!;
    private OpacityOptions _opacity = null!;
    /// <summary>A caixa de digitação do texto aberta (testes).</summary>
    internal Annotating.TypingBox? TypingText => _text;

    /// <summary>A barra do texto (estilo, fonte, negrito e tamanho).</summary>
    internal TextStyleBar TextStyle => _textBar;

    private bool _syncingBar; // a barra está mostrando o estilo do selecionado: mexer nela agora não muda nada

    /// <summary>A pasta dos quadros (o App põe "Quadros" dentro da pasta das capturas).</summary>
    internal static string Folder { get; set; } = Path.Combine(AppPaths.DefaultSaveFolder, "Quadros");

    /// <summary>O último quadro aberto, para reabrir nele (o App guarda em state.json).</summary>
    internal static string? LastFile { get; set; }

    internal static Action<string>? LastFileChanged { get; set; }

    /// <summary>Copia uma imagem (os testes trocam para não mexer na área de transferência de verdade).</summary>
    internal static Action<BitmapSource> CopyImage { get; set; } = bitmap => NativeClipboard.SetImage(bitmap, CaptureOutput.EncodePng(bitmap));

    internal static Func<uint> ClipboardVersion { get; set; } = NativeMethods.GetClipboardSequenceNumber;

    internal static BoardWindow? Current { get; private set; }

    internal BoardCanvas Board { get; }

    internal BoardDocument Document => Board.Document;

    internal string FilePath => _path;

    internal TextBox? TypingBox => _typing;

    internal BoardWindow(string path)
    {
        InitializeComponent();
        Icon = Ui.Theme.AppIcon();
        Ui.Theme.Use(this);
        Board = new BoardCanvas(new BoardDocument());
        Stage.Children.Insert(0, Board);
        _path = path;
        LoadInto(path);

        _autosave = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _autosave.Tick += (_, _) =>
        {
            _autosave.Stop();
            Save();
        };
        Document.Changed += () =>
        {
            Status.Text = Path.GetFileNameWithoutExtension(_path);
            UpdateState();
            UpdateFillGroup(); // desfazer muda a opacidade mostrada
            ScheduleSave();
        };
        Board.ViewChanged += () =>
        {
            ZoomLabel.Text = $"{Board.View.Zoom * 100:0}%";
            if (_typing is not null)
                PlaceTypingBox(); // a vista sozinha é gravada junto da próxima mudança e ao fechar
        };
        Board.TextRequested += BeginText;
        Board.SelectionChanged += () =>
        {
            SyncBarToSelection();
            UpdateFillGroup();
            UpdateTextBar();
        };
        Board.MouseRightButtonUp += OnBoardRightClick;
        Stage.PreviewMouseDown += (_, e) =>
        {
            // Clicar fora confirma o texto (o clique continua para o quadro); a barra do texto muda o texto aberto.
            if (_typing is not null && !(_text?.IsMouseOver ?? _typing.IsMouseOver) && !(_text is not null && TextBar.IsMouseOver))
                EndText();
        };

        BuildSwatches();
        // O quadro começa no texto simples, sem negrito (o editor, no contorno): em fundo claro, só a letra basta.
        _textBar = new TextStyleBar(this, TextLooks, FontButton, FontLabel, BoldButton, TextSizePanel, TextLook.Plain, TextAnnotation.DefaultFont,
            isBold: false, EditorPalette.TextSize[Board.SizeLevel]);
        _textBar.Changed += ApplyTextStyle;
        _textBar.SizePicked += ApplyTextSize;
        _textBar.SizeFieldLeft += OnTextSizeFieldLeft;
        _opacity = new OpacityOptions(this, Opacities);
        _opacity.Picked += SetImageOpacity;
        foreach (var tool in Tools.Children.OfType<RadioButton>())
            tool.Checked += (_, _) => SetTool(Enum.Parse<BoardTool>((string)tool.Tag), fromButton: true);
        foreach (var size in Sizes.Children.OfType<RadioButton>())
            size.Checked += (_, _) =>
            {
                if (!_syncingBar)
                    SetSize(int.Parse((string)size.Tag));
            };
        foreach (var end in Ends.Children.OfType<RadioButton>())
            end.Checked += (_, _) =>
            {
                if (!_syncingBar)
                    SetArrowEnds(Enum.Parse<ArrowEnds>((string)end.Tag));
            };
        foreach (var fill in Fills.Children.OfType<RadioButton>())
            fill.Checked += (_, _) =>
            {
                if (!_syncingBar)
                    SetFill(Enum.Parse<ShapeFill>((string)fill.Tag));
            };
        UndoButton.Click += (_, _) => Undo();
        RedoButton.Click += (_, _) => Redo();
        MenuButton.Click += (_, _) => ShowMainMenu();
        CopyButton.Click += (_, _) => CopyAsImage();
        ExportButton.Click += (_, _) => Export();
        ZoomInButton.Click += (_, _) => ZoomStep(zoomIn: true);
        ZoomOutButton.Click += (_, _) => ZoomStep(zoomIn: false);
        ZoomButton.Click += (_, _) => ZoomTo(1);
        FitButton.Click += (_, _) => FitToContent();

        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Space)
                Board.SpaceHeld = false;
        };
        Deactivated += (_, _) =>
        {
            Board.SpaceHeld = false;
            if (_autosave.IsEnabled)
            {
                // Saiu para outro programa com mudanças por gravar: não espera o resto do prazo.
                _autosave.Stop();
                Save();
            }
        };
        Drop += OnDrop;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        SourceInitialized += (_, _) => Ui.Theme.DarkTitleBar(this, BarColor);
        Loaded += (_, _) =>
        {
            if (Board.View == BoardView.Default && Document.Items.Count > 0)
                FitToContent();
            Board.Focus();
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            if (Current == this)
                Current = null;
        };
        UpdateState();
    }

    /// <summary>Abre o quadro (o último, se nenhum arquivo for pedido), ou traz para a frente o que já está aberto.</summary>
    public static BoardWindow Open(string? path = null)
    {
        if (Current is { } open)
        {
            if (path is not null && !SamePath(path, open._path))
                open.SwitchTo(path);
            if (open.WindowState == WindowState.Minimized)
                open.WindowState = WindowState.Normal;
            open.Activate();
            return open;
        }
        path ??= LastFile is { } last && File.Exists(last) ? last : NewPath();
        var window = new BoardWindow(path) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        Current = window;
        window.Show();
        window.Activate();
        return window;
    }

    /// <summary>Um nome novo na pasta dos quadros ("Quadro 2026-11-27 22.15.03.quadro").</summary>
    internal static string NewPath()
    {
        var name = $"Quadro {DateTime.Now:yyyy-MM-dd HH.mm.ss}";
        var path = Path.Combine(Folder, name + BoardFile.Extension);
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(Folder, $"{name} ({n}){BoardFile.Extension}");
        return path;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    // ---- arquivo ----

    private void LoadInto(string path)
    {
        BoardContent content = new([], BoardView.Default);
        if (File.Exists(path))
        {
            try
            {
                content = BoardFile.Load(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException
                                           or InvalidOperationException or NotSupportedException)
            {
                // Não grava por cima do arquivo que não abriu: segue num quadro novo.
                Log.Error($"Não consegui abrir o quadro {path}", ex);
                var message = $"{Path.GetFileName(path)}: {ex.Message}\n\nO quadro abre em branco, num arquivo novo.";
                if (IsLoaded)
                    DarkMessage.Tell(this, "Não deu para abrir o quadro", message);
                else
                    Loaded += (_, _) => DarkMessage.Tell(this, "Não deu para abrir o quadro", message);
                path = NewPath();
            }
        }
        _path = path;
        Board.ClearSelection();
        Document.Reset(content.Items);
        Board.View = content.View;
        _savedVersion = Document.Version;
        _savedView = Board.View;
        _fileBytes = FileSize(path);
        if (File.Exists(path))
            RememberAsLast();
        UpdateState();
    }

    /// <summary>Grava o atual e passa para outro arquivo (abrir, novo).</summary>
    internal void SwitchTo(string path)
    {
        EndText();
        Board.CancelGesture();
        if (!SaveOrAsk())
            return;
        LoadInto(path);
        if (IsLoaded && Document.Items.Count > 0 && Board.View == BoardView.Default)
            FitToContent();
    }

    private long _fileBytes; // o tamanho do arquivo na última gravação (ou ao abrir)

    /// <summary>
    /// Quanto esperar para gravar sozinho depois de uma mudança: o arquivo leva as imagens dentro e é regravado inteiro,
    /// então um quadro cheio de capturas grava menos vezes (1 s até 4 MB, mais 1 s a cada 4 MB, até 30 s).
    /// </summary>
    internal static TimeSpan SaveDelay(long bytes) => TimeSpan.FromSeconds(Math.Clamp(Math.Ceiling(bytes / (4.0 * 1024 * 1024)), 1, 30));

    /// <summary>Marca a gravação automática. Num quadro pequeno, conta da última mudança; num grande, da primeira, para não adiar sem fim.</summary>
    private void ScheduleSave()
    {
        var delay = SaveDelay(_fileBytes);
        if (_autosave.IsEnabled && delay > TimeSpan.FromSeconds(1))
            return;
        _autosave.Stop();
        _autosave.Interval = delay;
        _autosave.Start();
    }

    private static long FileSize(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private bool Dirty => Document.Version != _savedVersion || Board.View != _savedView;

    /// <summary>
    /// Grava o quadro se mudou. A conta (e o PNG das imagens novas) roda em segundo plano, um de cada vez; com
    /// <paramref name="wait"/>, espera terminar (fechar, trocar de arquivo). Um quadro vazio que nunca foi gravado
    /// não vira arquivo.
    /// </summary>
    /// <returns>Com <paramref name="wait"/>, false se a gravação falhou (ou não terminou em 15 s); sem, sempre true.</returns>
    internal bool Save(bool wait = false)
    {
        if (Dirty && (Document.Items.Count > 0 || File.Exists(_path)))
        {
            var content = new BoardContent(BoardFile.ForOtherThread(Document.Items), Board.View);
            var path = _path;
            _savedVersion = Document.Version;
            _savedView = Board.View;
            _saving = _saving.ContinueWith(_ => Write(path, content), TaskScheduler.Default);
        }
        if (!wait)
            return true;
        if (!_saving.Wait(TimeSpan.FromSeconds(15)))
        {
            Log.Warn($"O quadro ainda estava sendo gravado ao fechar: {_path}");
            return false;
        }
        if (_saving.Result)
            return true;
        _savedVersion = -1; // o aviso do Write ainda não chegou: a próxima tentativa grava de novo
        return false;
    }

    /// <summary>
    /// Grava e espera; se não deu, pergunta (salvar uma cópia em outro lugar, sair sem gravar ou desistir), para
    /// fechar ou trocar de quadro não perder as mudanças caladas.
    /// </summary>
    /// <returns>false se é para desistir de fechar ou trocar.</returns>
    internal bool SaveOrAsk()
    {
        while (!Save(wait: true))
        {
            var answer = AskSaveFailed(this);
            if (answer == MessageBoxResult.No)
                return true;
            if (answer != MessageBoxResult.Yes)
                return false;
            if (SaveCopyAs(saveFirst: false))
                return true;
        }
        return true;
    }

    /// <summary>A pergunta quando a gravação falha; os testes trocam.</summary>
    internal static Func<Window, MessageBoxResult> AskSaveFailed = owner => DarkMessage.Ask(owner,
        "Não deu para gravar o quadro", "As últimas mudanças ainda não estão no arquivo.",
        "Salve uma cópia em outro lugar ou desista para tentar de novo depois.", MessageBoxResult.Cancel,
        ("Salvar uma cópia…", MessageBoxResult.Yes), ("Continuar sem gravar", MessageBoxResult.No), ("Cancelar", MessageBoxResult.Cancel));

    private bool Write(string path, BoardContent content)
    {
        try
        {
            BoardFile.Save(path, content);
            var bytes = FileSize(path);
            Dispatcher.BeginInvoke(() =>
            {
                if (SamePath(path, _path))
                    _fileBytes = bytes;
                RememberAsLast();
                Status.Text = $"{Path.GetFileNameWithoutExtension(path)} · salvo";
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui gravar o quadro {path}", ex);
            Dispatcher.BeginInvoke(() =>
            {
                _savedVersion = -1; // tenta de novo na próxima mudança
                Status.Text = $"Não deu para gravar: {ex.Message}";
            });
            return false;
        }
    }

    private void RememberAsLast()
    {
        if (LastFile is not null && SamePath(LastFile, _path))
            return;
        LastFile = _path;
        LastFileChanged?.Invoke(_path);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        EndText();
        Board.CancelGesture();
        _autosave.Stop();
        if (!SaveOrAsk())
            e.Cancel = true;
    }

    private void NewBoard()
    {
        SwitchTo(NewPath());
        Board.View = BoardView.Default;
        _savedView = Board.View;
    }

    private void AskAndOpen()
    {
        Directory.CreateDirectory(Folder);
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Abrir quadro",
            Filter = BoardFile.Filter,
            InitialDirectory = Path.GetDirectoryName(_path) ?? Folder,
        };
        if (dialog.ShowDialog(this) == true)
            SwitchTo(dialog.FileName);
    }

    /// <summary>Grava uma cópia em outro lugar e continua nela (as próximas mudanças vão para o arquivo novo).</summary>
    /// <param name="saveFirst">false quando a gravação no arquivo atual acabou de falhar.</param>
    /// <returns>true se a cópia foi gravada.</returns>
    private bool SaveCopyAs(bool saveFirst = true)
    {
        EndText();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Salvar uma cópia do quadro",
            Filter = BoardFile.Filter,
            FileName = Path.GetFileName(_path),
            InitialDirectory = Path.GetDirectoryName(_path) ?? Folder,
        };
        if (dialog.ShowDialog(this) != true || (saveFirst && SamePath(dialog.FileName, _path)))
            return false;
        if (saveFirst)
            Save(wait: true);
        try
        {
            BoardFile.Save(dialog.FileName, new BoardContent(Document.Items, Board.View));
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui salvar o quadro em {dialog.FileName}", ex);
            DarkMessage.Tell(this, "Não deu para salvar", ex.Message);
            return false;
        }
        _path = dialog.FileName;
        _savedVersion = Document.Version;
        _savedView = Board.View;
        RememberAsLast();
        UpdateState();
        return true;
    }

    // ---- barra ----

    private void BuildSwatches()
    {
        foreach (var color in Palette)
        {
            var swatch = new RadioButton
            {
                GroupName = "Color",
                Style = (Style)FindResource("Swatch"),
                Background = new SolidColorBrush(color),
                IsChecked = color == Board.Color,
                ToolTip = $"#{color.R:X2}{color.G:X2}{color.B:X2}",
            };
            swatch.Checked += (_, _) =>
            {
                if (!_syncingBar)
                    SetColor(color);
            };
            Swatches.Children.Add(swatch);
        }
    }

    internal void SetTool(BoardTool tool, bool fromButton = false)
    {
        EndText();
        Board.CancelGesture();
        Board.Tool = tool;
        if (tool is BoardTool.Pen or BoardTool.Highlighter or BoardTool.Eraser or BoardTool.Hand)
            Board.ClearSelection();
        UpdateFillGroup();
        UpdateTextBar();
        if (!fromButton && Tools.Children.OfType<RadioButton>().FirstOrDefault(b => (string)b.Tag == tool.ToString()) is { } button)
            button.IsChecked = true;
        Board.Cursor = null;
    }

    internal void SetColor(Color color)
    {
        Board.Color = color;
        if (_text is { } typing)
        {
            typing.Color = color;
            typing.Restyle();
            return;
        }
        Board.ApplyToSelection(a => a.WithColor(KeepAlpha(a, color)));
    }

    /// <summary>O marca-texto continua translúcido na cor nova.</summary>
    private static Color KeepAlpha(Annotation item, Color color) =>
        item is FreehandAnnotation { Color.A: < 255 } stroke ? Color.FromArgb(stroke.Color.A, color.R, color.G, color.B) : color;

    internal void SetSize(int level)
    {
        Board.SizeLevel = level;
        _textBar.ShowSize(EditorPalette.TextSize[level]);
        if (_text is { } typing)
        {
            typing.Size = EditorPalette.TextSize[level];
            typing.Restyle();
            return;
        }
        Board.ApplyToSelection(a => a is FreehandAnnotation { Color.A: < 255 } stroke
            ? stroke with { Thickness = EditorPalette.Stroke[level] * 4 }
            : a.WithSize(level));
    }

    /// <summary>Pontas da próxima seta e das selecionadas (seta ↔ linha), como no editor.</summary>
    internal void SetArrowEnds(ArrowEnds ends)
    {
        Board.ArrowEnds = ends;
        var syncing = _syncingBar;
        _syncingBar = true;
        foreach (var option in Ends.Children.OfType<RadioButton>())
            option.IsChecked = (string)option.Tag == ends.ToString();
        _syncingBar = syncing;
        if (!syncing)
            Board.ApplyToSelection(a => AnnotationStyle.WithEnds(a, ends));
        UpdateFillGroup();
    }

    internal void SetFill(ShapeFill fill)
    {
        Board.Fill = fill;
        Board.ApplyToSelection(a => a switch
        {
            RectangleAnnotation r => r with { Fill = fill },
            EllipseAnnotation e => e with { Fill = fill },
            _ => a,
        });
    }

    /// <summary>
    /// Ao selecionar, a barra passa a mostrar a cor, o tamanho e o preenchimento dos selecionados (o que eles têm em
    /// comum), como no editor, sem mudar nada; a próxima forma sai com eles.
    /// </summary>
    private void SyncBarToSelection()
    {
        var chosen = Board.Selection.Where(i => i < Document.Items.Count).Select(i => Document.Items[i]).ToList();
        if (chosen.Count == 0)
            return;
        _syncingBar = true;
        try
        {
            if (AnnotationStyle.Common(chosen, AnnotationStyle.ColorOf) is { } color)
            {
                Board.Color = color;
                foreach (var swatch in Swatches.Children.OfType<RadioButton>())
                    swatch.IsChecked = swatch.Background is SolidColorBrush brush && brush.Color == color;
            }
            if (AnnotationStyle.Common(chosen, AnnotationStyle.LevelOf) is { } level)
            {
                Board.SizeLevel = level;
                foreach (var size in Sizes.Children.OfType<RadioButton>())
                    size.IsChecked = (string)size.Tag == level.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            var texts = chosen.OfType<TextAnnotation>().ToList();
            if (texts.Count > 0 && texts.All(t => t.Look == texts[0].Look && t.Font == texts[0].Font && t.Bold == texts[0].Bold))
                _textBar.Show(texts[0].Look, texts[0].Font, texts[0].Bold);
            if (texts.Count > 0)
                _textBar.ShowSize(texts.All(t => Math.Abs(t.FontSize - texts[0].FontSize) < 0.05) ? texts[0].FontSize : null);
            if (AnnotationStyle.Common(chosen, AnnotationStyle.EndsOf) is { } ends)
                SetArrowEnds(ends);
            if (AnnotationStyle.Common(chosen, AnnotationStyle.FillOf) is { } fill)
            {
                Board.Fill = fill;
                foreach (var option in Fills.Children.OfType<RadioButton>())
                    option.IsChecked = (string)option.Tag == fill.ToString();
            }
        }
        finally
        {
            _syncingBar = false;
        }
    }

    /// <summary>Estilo, fonte ou negrito escolhidos: valem para o texto sendo digitado, ou para os textos selecionados, e para os próximos.</summary>
    private void ApplyTextStyle()
    {
        if (_syncingBar)
            return;
        if (_text is { } typing)
        {
            typing.Look = _textBar.Look;
            typing.Font = _textBar.Font;
            typing.Bold = _textBar.Bold;
            typing.Restyle();
            return;
        }
        Board.ApplyToSelection(a => a is TextAnnotation text ? text with { Look = _textBar.Look, Font = _textBar.Font, Bold = _textBar.Bold } : a);
    }

    /// <summary>O tamanho da letra dos próximos textos (o da barra do texto).</summary>
    internal double TextSize => _textBar.Size;

    /// <summary>Muda o tamanho da letra como o campo da barra.</summary>
    internal void SetTextSize(double size) => _textBar.PickSize(size);

    /// <summary>Tamanho da letra escolhido: vale para o texto sendo digitado, ou para os textos selecionados, e para os próximos.</summary>
    private void ApplyTextSize(double size)
    {
        if (_syncingBar)
            return;
        if (_text is { } typing)
        {
            typing.Size = size;
            typing.Restyle();
            typing.Place();
            return;
        }
        if (Board.Selection.Any(i => i < Document.Items.Count && Document.Items[i] is TextAnnotation text && Math.Abs(text.FontSize - size) > 0.01))
            Board.ApplyToSelection(a => a is TextAnnotation text ? text with { FontSize = size } : a);
    }

    /// <summary>Com textos selecionados (só textos), ou com a ferramenta de texto e nada selecionado, Ctrl+Shift+&gt; e &lt; mudam a letra.</summary>
    private bool TextSizeKeys => Board.Selection.Count > 0
        ? Board.Selection.All(i => i < Document.Items.Count && Document.Items[i] is TextAnnotation)
        : Board.Tool == BoardTool.Text;

    /// <summary>Saiu do campo do tamanho: o foco volta à caixa de digitação (Enter, Esc) ou o texto é confirmado (clicou em outro lugar).</summary>
    private void OnTextSizeFieldLeft(IInputElement? focus)
    {
        if (_text is { } typing)
        {
            if (focus is null)
                typing.Box.Focus();
            else if (!ReferenceEquals(focus, typing.Box))
            {
                EndText();
                Board.Focus();
            }
        }
        else if (focus is null)
        {
            Board.Focus();
        }
    }

    /// <summary>A barra do texto aparece com a ferramenta de texto, digitando um texto ou com um texto selecionado.</summary>
    private void UpdateTextBar()
    {
        var show = Board.Tool == BoardTool.Text || _text is not null
            || Board.Selection.Any(i => i < Document.Items.Count && Document.Items[i] is TextAnnotation);
        TextBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>O preenchimento só aparece para retângulo e elipse (a ferramenta ou um selecionado): a barra cabe em meia tela.</summary>
    private void UpdateFillGroup()
    {
        var shapes = Board.Tool is BoardTool.Rectangle or BoardTool.Ellipse
            || Board.Selection.Any(i => i < Document.Items.Count && Document.Items[i] is RectangleAnnotation or EllipseAnnotation);
        FillGroup.Visibility = shapes ? Visibility.Visible : Visibility.Collapsed;
        var arrows = Board.Tool == BoardTool.Arrow
            || Board.Selection.Any(i => i < Document.Items.Count && Document.Items[i] is ArrowAnnotation or LineAnnotation);
        EndsGroup.Visibility = arrows ? Visibility.Visible : Visibility.Collapsed;
        var chosen = Board.Selection.Where(i => i < Document.Items.Count).Select(i => Document.Items[i]).ToList();
        var images = chosen.Count > 0 && chosen.All(a => a is ImageAnnotation);
        OpacityGroup.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        if (images)
            _opacity?.Show(OpacityOptions.CommonOf(chosen));
    }

    /// <summary>A opacidade das imagens selecionadas (1 = opaca): sobrepor uma captura a outra.</summary>
    internal void SetImageOpacity(double opacity)
    {
        opacity = ImageAnnotation.ClampOpacity(opacity);
        _opacity.Show(opacity);
        if (Board.Selection.Any(i => i < Document.Items.Count && Document.Items[i] is ImageAnnotation image && Math.Abs(image.Opacity - opacity) > 0.001))
            Board.ApplyToSelection(a => a is ImageAnnotation image ? image with { Opacity = opacity } : a);
    }

    private void UpdateState()
    {
        UndoButton.IsEnabled = Document.CanUndo;
        RedoButton.IsEnabled = Document.CanRedo;
        EmptyHint.Visibility = Document.Items.Count == 0 && _typing is null ? Visibility.Visible : Visibility.Collapsed;
        var name = Path.GetFileNameWithoutExtension(_path);
        Title = $"{name} – Quadro – {AppInfo.Name}";
        if (string.IsNullOrEmpty(Status.Text) || !Status.Text.StartsWith(name, StringComparison.Ordinal))
            Status.Text = File.Exists(_path) ? name : $"{name} · grava sozinho na pasta Quadros";
    }

    private void Undo()
    {
        EndText();
        Board.CancelGesture();
        Board.ClearSelection();
        Document.Undo();
    }

    private void Redo()
    {
        EndText();
        Board.CancelGesture();
        Board.ClearSelection();
        Document.Redo();
    }

    // ---- vista ----

    private Point StageCenter => new(Board.ActualWidth / 2, Board.ActualHeight / 2);

    private void ZoomStep(bool zoomIn) => ZoomTo(BoardView.Step(Board.View.Zoom, zoomIn));

    private void ZoomTo(double zoom) => Board.View = Board.View.ZoomAt(StageCenter, zoom);

    /// <summary>Mostra tudo (ou só a seleção), sem passar de 100%.</summary>
    internal void FitToContent()
    {
        var items = Board.Selection.Count > 0 ? Board.Selection.Select(i => Document.Items[i]) : Document.Items;
        var bounds = AnnotationList.BoundsOf(items);
        if (bounds.IsEmpty)
        {
            Board.View = BoardView.Default;
            return;
        }
        Board.View = BoardView.Fit(bounds, Board.RenderSize);
    }

    // ---- teclado ----

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_typing is not null || e.OriginalSource is TextBox)
            return; // a caixa de texto cuida das teclas (Esc confirma; ver BeginText)
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        var ctrl = mods.HasFlag(ModifierKeys.Control);
        var shift = mods.HasFlag(ModifierKeys.Shift);
        e.Handled = true;
        switch (key)
        {
            case Key.Space:
                Board.SpaceHeld = true;
                Board.Cursor = Cursors.SizeAll;
                return;
            case Key.Z when ctrl && shift:
            case Key.Y when ctrl:
                Redo();
                return;
            case Key.Z when ctrl:
                Undo();
                return;
            case Key.A when ctrl:
                SetTool(BoardTool.Select);
                Board.Select(Enumerable.Range(0, Document.Items.Count));
                return;
            case Key.C when ctrl && shift:
                CopyAsImage();
                return;
            case Key.S when ctrl && shift:
                Export();
                return;
            case Key.S when ctrl:
                Save();
                return;
            case Key.C when ctrl:
                Copy();
                return;
            case Key.X when ctrl:
                if (Copy())
                    DeleteSelection();
                return;
            case Key.V when ctrl:
                _ = Paste();
                return;
            case Key.D when ctrl:
                Duplicate();
                return;
            case Key.N when ctrl:
                NewBoard();
                return;
            case Key.O when ctrl:
                AskAndOpen();
                return;
            case Key.OemPlus or Key.Add when ctrl:
                ZoomStep(zoomIn: true);
                return;
            case Key.OemMinus or Key.Subtract when ctrl:
                ZoomStep(zoomIn: false);
                return;
            case Key.D0 or Key.NumPad0 when ctrl:
                FitToContent();
                return;
            case Key.D1 or Key.NumPad1 when ctrl:
                ZoomTo(1);
                return;
            case Key.Delete or Key.Back:
                DeleteSelection();
                return;
            case Key.Escape:
                if (Board.IsBusy)
                    Board.CancelGesture();
                else if (Board.Selection.Count > 0)
                    Board.ClearSelection();
                else
                    SetTool(BoardTool.Select);
                return;
            case Key.Enter when Board.Selection.Count == 1 && Document.Items[Board.Selection[0]] is TextAnnotation or NoteAnnotation:
                BeginText(Board.Selection[0], default);
                return;
            case Key.OemPeriod or Key.OemComma when ctrl && shift && TextSizeKeys:
                _textBar.HandleKey(key, ModifierKeys.Control | ModifierKeys.Shift);
                return;
            case Key.OemCloseBrackets:
                Reorder(front: true);
                return;
            case Key.OemOpenBrackets:
                Reorder(front: false);
                return;
            case Key.Left or Key.Right or Key.Up or Key.Down when Board.Selection.Count > 0:
                var step = (shift ? 10 : 1) / Board.View.Zoom;
                var delta = key switch { Key.Left => new Vector(-step, 0), Key.Right => new Vector(step, 0), Key.Up => new Vector(0, -step), _ => new Vector(0, step) };
                Board.ApplyToSelection(a => a.Offset(delta));
                return;
        }
        if (mods == ModifierKeys.None && PlainKey(key))
            return;
        e.Handled = false;
    }

    /// <summary>
    /// Uma tecla sem modificador: a ferramenta, a linha (L, a seta sem ponta, como no editor) ou uma cor (2 a 6, os
    /// mesmos números escolhem as mesmas cores do editor; o 1 é a seleção nas duas telas). false se a tecla não é de nada.
    /// </summary>
    internal bool PlainKey(Key key)
    {
        if (key is >= Key.D2 and <= Key.D6 or >= Key.NumPad2 and <= Key.NumPad6)
        {
            // O número escolhe a cor que ele escolhe no editor (2 amarelo, 3 verde, 4 azul, 5 preto, 6 branco).
            var color = EditorPalette.Swatches[key >= Key.NumPad2 ? key - Key.NumPad2 + 1 : key - Key.D2 + 1];
            if (Swatches.Children.OfType<RadioButton>().FirstOrDefault(s => s.Background is SolidColorBrush b && b.Color == color) is { } swatch)
            {
                if (swatch.IsChecked == true)
                    SetColor(color);
                else
                    swatch.IsChecked = true;
            }
            return true;
        }
        if (ToolForKey(key) is not { } tool)
            return false;
        if (key is Key.A or Key.L)
            Board.ClearSelection(); // como no editor: a tecla escolhe a próxima seta, não converte a recém-desenhada
        SetTool(tool);
        if (key == Key.L)
            SetArrowEnds(ArrowEnds.Line);
        else if (key == Key.A && Board.ArrowEnds == ArrowEnds.Line)
            SetArrowEnds(ArrowEnds.One); // a tecla da seta volta a ter ponta
        return true;
    }

    internal static BoardTool? ToolForKey(Key key) => key switch
    {
        Key.V or Key.D1 or Key.NumPad1 => BoardTool.Select,
        Key.H => BoardTool.Hand,
        Key.D => BoardTool.Pen, // o P é o esconder do editor: no quadro, a caneta fica só no D
        Key.M => BoardTool.Highlighter,
        Key.B => BoardTool.Eraser,
        Key.A or Key.L => BoardTool.Arrow,
        Key.R => BoardTool.Rectangle,
        Key.E or Key.O => BoardTool.Ellipse,
        Key.T => BoardTool.Text,
        Key.N => BoardTool.Note,
        _ => null,
    };

    // ---- editar ----

    internal void DeleteSelection()
    {
        if (Board.Selection.Count == 0)
            return;
        var chosen = Board.Selection.ToList();
        Board.ClearSelection();
        Document.Commit(AnnotationList.Remove(Document.Items, chosen));
    }

    internal void Duplicate()
    {
        if (Board.Selection.Count == 0)
            return;
        var offset = new Vector(16, 16) / Math.Max(0.25, Board.View.Zoom);
        Board.AddAndSelect([.. Board.Selection.Select(i => Document.Items[i].Offset(offset))]);
    }

    private void Reorder(bool front)
    {
        if (Board.Selection.Count == 0)
            return;
        var (items, indices) = AnnotationList.Reorder(Document.Items, Board.Selection, front);
        Document.Commit(items);
        Board.Select(indices);
    }

    /// <summary>Ctrl+C: com seleção, guarda os itens (para colar no quadro) e põe a imagem deles na área de transferência; sem, copia o quadro inteiro como imagem.</summary>
    /// <returns>false se a área de transferência não aceitou (o recortar então não apaga).</returns>
    internal bool Copy()
    {
        if (Board.Selection.Count == 0)
        {
            CopyAsImage();
            return false;
        }
        var chosen = Board.Selection.Select(i => Document.Items[i]).ToList();
        if (!TryCopyImage(BoardCanvas.Render(chosen)))
            return false;
        AnnotationClipboard.HoldFromBoard(chosen, ClipboardVersion()); // também para o Ctrl+V do editor
        return true;
    }

    /// <summary>
    /// Ctrl+V: os itens copiados aqui (enquanto a área de transferência não mudar), senão a imagem copiada (uma
    /// captura, um arquivo de imagem copiado no Explorer), senão o texto copiado.
    /// </summary>
    /// <returns>true se entrou uma imagem ou um texto de fora (no meio da vista), false se nada ou os itens copiados aqui.</returns>
    internal bool Paste()
    {
        EndText();
        SetTool(BoardTool.Select);
        // Os itens copiados aqui ou no editor (as anotações de uma captura), enquanto a área de transferência não mudou.
        if (AnnotationClipboard.TakeForBoard(ClipboardVersion()) is { } copied)
        {
            var offset = new Vector(24, 24) * copied.Pastes / Math.Max(0.25, Board.View.Zoom);
            var visible = Board.RenderSize.Width > 0 ? Board.VisibleWorld : Rect.Empty;
            Board.AddAndSelect([.. AnnotationClipboard.Place(copied.Items, offset, visible)]);
            return false;
        }
        if (ImageFiles.FromClipboard() is { } image)
        {
            AddImage(image, Board.CenterWorld);
            return true;
        }
        try
        {
            if (Clipboard.ContainsText() && Clipboard.GetText().Trim() is { Length: > 0 } text)
            {
                AddText(text, Board.CenterWorld);
                return true;
            }
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            Log.Warn($"Não deu para ler o texto copiado: {ex.Message}");
        }
        return false;
    }

    /// <summary>
    /// Um grupo vindo de fora (o "Abrir no quadro" do editor): no meio da vista, selecionado; se não cabe nela, a vista
    /// se afasta até ele caber.
    /// </summary>
    internal void AddGroup(IReadOnlyList<Annotation> items)
    {
        if (items.Count == 0)
            return;
        EndText();
        SetTool(BoardTool.Select);
        var bounds = AnnotationList.BoundsOf(items);
        var visible = Board.RenderSize.Width > 0 ? Board.VisibleWorld : new Rect(0, 0, 1600, 1000);
        var shift = new Point(visible.X + visible.Width / 2, visible.Y + visible.Height / 2) - new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        Board.AddAndSelect([.. items.Select(a => a.Offset(shift))]);
        bounds.Offset(shift);
        if (Board.RenderSize.Width > 0 && (bounds.Width > visible.Width || bounds.Height > visible.Height))
            Board.View = BoardView.Fit(bounds, Board.RenderSize);
    }

    /// <summary>Põe a imagem no quadro, centrada no ponto: no tamanho dela, ou menor se não couber em 80% da vista.</summary>
    internal void AddImage(BitmapSource image, Point center)
    {
        image = BoardFile.Frozen(image);
        var visible = Board.RenderSize.Width > 0 ? Board.VisibleWorld : new Rect(0, 0, 1600, 1000);
        var scale = Math.Min(1, Math.Min(visible.Width * 0.8 / image.PixelWidth, visible.Height * 0.8 / image.PixelHeight));
        var size = new Size(image.PixelWidth * scale, image.PixelHeight * scale);
        Board.AddAndSelect(new ImageAnnotation(new Rect(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height), image));
    }

    internal void AddText(string text, Point at) =>
        Board.AddAndSelect(new TextAnnotation(at, text, Board.Color, _textBar.Size, _textBar.Look, _textBar.Font, _textBar.Bold)
            .WrappedAt(TextAnnotation.AutoWidth(_textBar.Size))); // um parágrafo colado não vira uma linha sem fim

    /// <summary>Copia o quadro inteiro (ou a seleção) como imagem para colar em outro programa.</summary>
    internal void CopyAsImage()
    {
        EndText();
        var items = ItemsToExport();
        if (items.Count == 0)
            return;
        if (TryCopyImage(BoardCanvas.Render(items, scale: 2)))
            Status.Text = Board.Selection.Count > 0 ? "Seleção copiada como imagem" : "Quadro copiado como imagem";
    }

    private bool TryCopyImage(BitmapSource bitmap)
    {
        try
        {
            CopyImage(bitmap);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            Log.Warn($"Não deu para copiar a imagem do quadro: {ex.Message}");
            Status.Text = "Não deu para copiar: a área de transferência está ocupada";
            return false;
        }
    }

    private IReadOnlyList<Annotation> ItemsToExport() =>
        Board.Selection.Count > 0 ? [.. Board.Selection.Select(i => Document.Items[i])] : Document.Items;

    private void Export()
    {
        EndText();
        var items = ItemsToExport();
        if (items.Count == 0)
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar o quadro como imagem",
            Filter = "Imagem PNG (*.png)|*.png",
            FileName = Path.GetFileNameWithoutExtension(_path) + ".png",
            InitialDirectory = Path.GetDirectoryName(_path) ?? Folder,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            SafeFile.WriteAllBytes(dialog.FileName, CaptureOutput.EncodePng(BoardCanvas.Render(items, scale: 2)));
            Status.Text = $"Exportado: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Não consegui exportar o quadro para {dialog.FileName}", ex);
            DarkMessage.Tell(this, "Não deu para exportar", ex.Message);
        }
    }

    private void InsertImages()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pôr imagens no quadro",
            Filter = ImageFiles.OpenFilter,
            Multiselect = true,
            InitialDirectory = EditorWindow.SaveFolder,
        };
        if (dialog.ShowDialog(this) == true)
            AddFiles(dialog.FileNames, Board.CenterWorld);
    }

    /// <summary>Imagens soltas ou escolhidas: uma ao lado da outra a partir do ponto.</summary>
    internal void AddFiles(IEnumerable<string> files, Point at)
    {
        SetTool(BoardTool.Select);
        var added = new List<int>();
        foreach (var file in files.Where(ImageFiles.IsImage))
        {
            try
            {
                var image = ImageFiles.Load(file).Pixels.Bitmap;
                AddImage(image, at);
                added.Add(Document.Items.Count - 1);
                at.Offset(Document.Items[^1].Bounds.Width + 24, 0);
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or InvalidOperationException)
            {
                Log.Warn($"Não abri {file} no quadro: {ex.Message}");
                Status.Text = $"Não deu para abrir {Path.GetFileName(file)}";
            }
        }
        if (added.Count > 1)
            Board.Select(added);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
            return;
        EndText();
        if (files.FirstOrDefault(BoardFile.IsBoard) is { } board)
        {
            SwitchTo(board);
            return;
        }
        AddFiles(files, Board.View.ToWorld(e.GetPosition(Board)));
        Activate();
    }

    // ---- menus ----

    private void ShowMainMenu()
    {
        EndText();
        var menu = Ui.Theme.Menu();
        Item(menu, "Novo quadro", "Ctrl+N", NewBoard);
        Item(menu, "Abrir quadro…", "Ctrl+O", AskAndOpen);
        Item(menu, "Salvar uma cópia como…", null, () => SaveCopyAs());
        Item(menu, "Mostrar na pasta", null, () =>
        {
            Save(wait: true);
            if (File.Exists(_path))
                CaptureOutput.RevealInExplorer(_path);
            else
                CaptureOutput.OpenFolder(Folder);
        });
        menu.Items.Add(new Separator());
        Item(menu, "Pôr imagens…", null, InsertImages);
        Item(menu, "Colar", "Ctrl+V", () => Paste());
        menu.Items.Add(new Separator());
        Item(menu, "Copiar como imagem", "Ctrl+Shift+C", CopyAsImage, Document.Items.Count > 0);
        Item(menu, "Exportar como PNG…", "Ctrl+Shift+S", Export, Document.Items.Count > 0);
        menu.Items.Add(new Separator());
        Item(menu, "Mostrar tudo", "Ctrl+0", FitToContent, Document.Items.Count > 0);
        menu.PlacementTarget = MenuButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnBoardRightClick(object sender, MouseButtonEventArgs e)
    {
        EndText();
        Board.CancelGesture();
        var world = Board.View.ToWorld(e.GetPosition(Board));
        var hit = Board.HitItem(world);
        if (hit >= 0 && !Board.Selection.Contains(hit))
            Board.Select([hit]);
        else if (hit < 0)
            Board.ClearSelection();
        var menu = Ui.Theme.Menu();
        if (Board.Selection.Count > 0)
        {
            if (Board.Selection.Count == 1 && Document.Items[Board.Selection[0]] is ImageAnnotation image)
                Item(menu, "Abrir no editor", null, () => EditorWindow.Open(image.Image, null));
            if (Board.Selection.Count == 1 && Document.Items[Board.Selection[0]] is TextAnnotation or NoteAnnotation)
                Item(menu, "Editar o texto", "Enter", () => BeginText(Board.Selection[0], default));
            Item(menu, "Copiar", "Ctrl+C", () => Copy());
            Item(menu, "Recortar", "Ctrl+X", () =>
            {
                if (Copy())
                    DeleteSelection();
            });
            Item(menu, "Duplicar", "Ctrl+D", Duplicate);
            Item(menu, "Trazer para a frente", "]", () => Reorder(front: true));
            Item(menu, "Mandar para trás", "[", () => Reorder(front: false));
            Item(menu, "Copiar como imagem", "Ctrl+Shift+C", CopyAsImage);
            Item(menu, "Apagar", "Delete", DeleteSelection);
        }
        else
        {
            var at = world;
            Item(menu, "Colar", "Ctrl+V", () =>
            {
                // A imagem ou o texto colados vão para onde o clique foi, não para o meio da vista.
                if (Paste() && Board.Selection.Count == 1)
                    Board.ApplyToSelection(a => a.Offset(at - Center(a.Bounds)));
            });
            Item(menu, "Pôr imagens…", null, InsertImages);
            Item(menu, "Escrever aqui", "T", () => BeginText(null, at));
            Item(menu, "Selecionar tudo", "Ctrl+A", () => Board.Select(Enumerable.Range(0, Document.Items.Count)), Document.Items.Count > 0);
            Item(menu, "Mostrar tudo", "Ctrl+0", FitToContent, Document.Items.Count > 0);
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static void Item(ContextMenu menu, string header, string? keys, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, InputGestureText = keys ?? "", IsEnabled = enabled };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    // ---- texto e notas ----

    /// <summary>
    /// Abre a caixa de digitação: num texto ou nota existente (<paramref name="index"/>) ou num texto novo em
    /// <paramref name="world"/>. Enter quebra a linha; Esc, Ctrl+Enter ou clicar fora confirmam. O texto usa a caixa do
    /// editor (<see cref="Annotating.TypingBox"/>, com as alças e o estilo); a nota, uma caixa centrada do tamanho dela.
    /// </summary>
    internal void BeginText(int? index, Point world)
    {
        EndText();
        var item = index is int i ? Document.Items[i] : null;
        _typingIndex = index;
        if (item is NoteAnnotation note)
        {
            var box = new TextBox
            {
                AcceptsReturn = true,
                AcceptsTab = false,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                MinWidth = 24,
                Text = note.Text,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(note.Ink),
                FontFamily = TextAnnotation.Family,
            };
            box.CaretBrush = box.Foreground;
            Board.Editing = (index!.Value, note with { Text = "" });
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape || (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
                {
                    e.Handled = true;
                    EndText();
                    Board.Focus();
                }
            };
            box.LostKeyboardFocus += (_, _) =>
            {
                if (_typing == box)
                    EndText();
            };
            _typing = box;
            Overlay.Children.Add(box);
            PlaceTypingBox();
            UpdateState();
            box.CaretIndex = box.Text.Length;
            box.Focus();
            Keyboard.Focus(box);
            return;
        }

        var existing = item as TextAnnotation;
        if (existing is not null)
        {
            Board.Editing = (index!.Value, null);
            _syncingBar = true;
            try
            {
                _textBar.Show(existing.Look, existing.Font, existing.Bold);
                _textBar.ShowSize(existing.FontSize);
            }
            finally
            {
                _syncingBar = false;
            }
        }
        var start = existing ?? new TextAnnotation(world, "", Board.Color, _textBar.Size, _textBar.Look, _textBar.Font, _textBar.Bold);
        var typing = new Annotating.TypingBox(Overlay, Board.View.ToScreen, () => Board.View.Zoom, Ui.Theme.Accent,
            Brushes.Transparent, enterCommits: false, start);
        // Ctrl+Shift+> e < mudam a letra digitando, e o campo do tamanho pega o foco sem confirmar o texto.
        typing.StaysOpenFor = focus => _textBar.Owns(focus);
        typing.Box.PreviewKeyDown += (_, e) =>
        {
            if (_textBar.HandleKey(e.Key, TextStyleBar.Modifiers))
                e.Handled = true;
        };
        typing.Finished += () =>
        {
            EndText();
            Board.Focus();
        };
        _text = typing;
        _typing = typing.Box;
        UpdateTextBar();
        UpdateState();
        Keyboard.Focus(typing.Box);
    }

    /// <summary>A caixa em cima do texto ou da nota, no zoom da vista (acompanha a roda e o arrasto da vista).</summary>
    private void PlaceTypingBox()
    {
        if (_text is { } typing)
        {
            typing.Restyle(); // a letra acompanha o zoom
            typing.Place();
            return;
        }
        if (_typing is not { } box || _typingIndex is not int i || Document.Items[i] is not NoteAnnotation note)
            return;
        var zoom = Board.View.Zoom;
        var rect = Board.ScreenRect(note.Rect);
        var pad = note.Padding * zoom;
        box.Width = Math.Max(10, rect.Width - 2 * pad);
        box.Height = Math.Max(10, rect.Height - 2 * pad);
        box.FontSize = Math.Max(1, note.FontSize * zoom);
        Canvas.SetLeft(box, rect.X + pad);
        Canvas.SetTop(box, rect.Y + pad);
    }

    /// <summary>Confirma o que foi digitado: texto vazio some (ou nem entra); a nota fica, mesmo vazia.</summary>
    internal void EndText()
    {
        if (_typing is not { } box)
            return;
        var typing = _text;
        _typing = null;
        _text = null;
        if (typing is not null)
            typing.Close();
        else
            Overlay.Children.Remove(box);
        Board.Editing = null;
        var index = _typingIndex;
        _typingIndex = null;
        var items = Document.Items;
        if (typing is null)
        {
            if (index is int n && n < items.Count && items[n] is NoteAnnotation note)
                Document.Commit(AnnotationList.Replace(items, [n], _ => note with { Text = box.Text.Trim() }));
            UpdateState();
            return;
        }
        var result = typing.Result;
        if (index is int i && i < items.Count && items[i] is TextAnnotation)
        {
            if (result.Text.Trim().Length == 0)
            {
                Board.ClearSelection();
                Document.Commit(AnnotationList.Remove(items, [i]));
            }
            else
            {
                Document.Commit(AnnotationList.Replace(items, [i], _ => result));
                Board.Select([i]);
            }
        }
        else if (result.Text.Trim().Length > 0)
        {
            Board.AddAndSelect(result);
        }
        UpdateTextBar();
        UpdateState();
    }
}
