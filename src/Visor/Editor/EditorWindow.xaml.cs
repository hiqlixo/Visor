using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Capture;
using Visor.Annotating;
using Visor.Infrastructure;
using Visor.Native;
using Visor.Output;
using Visor.Recognition;
using Visor.Settings;
using Microsoft.Win32;

namespace Visor.Editor;

/// <summary>
/// Editor de uma captura, no estilo do Shottr: ferramentas com atalho de uma letra, cores de
/// 1 a 6, desfazer ilimitado, copiar, salvar e arrastar a imagem pronta para outro app. Também
/// é o visualizador de imagens do PC: abre qualquer arquivo, percorre a pasta com ← e →, gira,
/// espelha, redimensiona e manda para a Lixeira.
/// </summary>
internal partial class EditorWindow : Window
{
    private static Dictionary<string, string[]> _toolShortcuts = EditorShortcuts.Defaults();
    private static Dictionary<string, string> _toolMap = EditorShortcuts.Map(_toolShortcuts);

    /// <summary>
    /// As teclas das ferramentas (configurações → "Teclas do editor"); o App põe as do settings.json.
    /// Valem para os editores abertos a partir da próxima tecla; as dicas dos botões, nos que abrirem depois.
    /// </summary>
    internal static Dictionary<string, string[]> ToolShortcuts
    {
        get => _toolShortcuts;
        set
        {
            _toolShortcuts = value;
            _toolMap = EditorShortcuts.Map(value);
        }
    }

    private readonly EditorDocument _document;
    private readonly EditorCanvas _canvas;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private TypingBox? _typing; // a caixa de digitação aberta (Annotating\TypingBox, a mesma do quadro)
    private TextStyleBar _textBar = null!;
    private int? _textEditing;
    private TextLook _textLook;                          // estilo, fonte e negrito do texto sendo
    private string _textFont = TextAnnotation.DefaultFont; // digitado e dos próximos (o último escolhido)
    private bool _textBold = true;
    private bool _syncingBar; // a barra está só mostrando a anotação selecionada, não mudando nada
    private int _savedVersion; // o arquivo em Path corresponde a esta versão
    private int _openedVersion; // como a imagem abriu (ou foi descartada): fechar sem mexer nela não grava nada
    private int _cleanVersion; // versão já salva (numa captura, também copiada ou arrastada): fechar não pergunta nada
    private bool _overwriteConfirmed; // já disseram "substituir" para este arquivo
    private int? _fileOrientation; // orientação EXIF do JPEG como foi aberto; null se o arquivo foi regravado (ou não é JPEG)
    private int _pages = 1; // páginas do TIFF aberto: com mais de uma, o "Salvar" vira "Salvar como"
    private double? _fitMaxZoom; // ajustando à janela (com este zoom máximo); null = zoom escolhido à mão
    private (int Width, int Height) _shownSize; // tamanho da imagem final no último ajuste
    private string[]? _folder; // imagens da pasta do arquivo aberto, na ordem do Explorer
    private string? _folderDir;
    private string? _folderRefreshedFor;
    private string? _pendingPath; // arquivo sendo aberto em segundo plano (← e → seguidas)
    private string? _failedPath;  // o último que não abriu com ← →: a próxima seta no mesmo sentido parte dele (senão travava nele)
    private int _failedDirection;
    private int _loadTicket;
    private (string Path, Task<LoadedImage> Task)? _prefetch; // a próxima imagem, já decodificada
    private Point? _panFrom;
    private Vector _panOffset;
    private bool _spaceDown;
    private bool _closed;
    private (WindowState State, WindowStyle Style, ResizeMode Resize)? _beforeFullScreen;
    private readonly DispatcherTimer _animationTimer = new();
    private bool _infoOpen; // painel de informações (I); some na tela cheia, volta depois
    private ImagePixels? _filePixels;  // a base como veio do arquivo: outra (girada, ajustada) também é edição a guardar
    private EditSnapshot? _cleanState; // a última versão aceita (copiada, salva ou arrastada): é a que fica guardada ao sair
    private bool _cleanMatchesFile;    // o arquivo já tem a _cleanState gravada
    private bool _restoredHint;        // abriu com a edição guardada: avisa quando a janela aparecer
    private PointerAnnotation? _capturedPointer; // o ponteiro gravado na captura (aparecendo ou não): Ctrl+M liga e desliga

    private EditorWindow(ImagePixels pixels, string? path, BitmapMetadata? metadata, GifAnimation? animation = null, int pages = 1,
        PointerShot? pointer = null, bool pointerInFile = false)
    {
        InitializeComponent();
        _pages = pages;
        Ui.Theme.Use(this); // menus, dicas e barras de rolagem escuros
        _document = new EditorDocument(pixels, path, metadata, animation);
        _restoredHint = RestoreEdits(allowed: animation is null && pages == 1);
        OfferPointer(pointer, pointerInFile);
        _openedVersion = _document.Version;
        _fileOrientation = JpegOrientation(path, metadata);
        _canvas = new EditorCanvas(_document);
        _shownSize = _document.OutputSize;
        _shownOrigin = CanvasOrigin();
        Stage.Children.Insert(0, _canvas);
        Icon = LoadIcon();
        UpdateTitle();
        SizeToImage();

        BuildSwatches();
        BuildSizes();
        BuildTextBar();
        BuildToolOptions();
        LowerOptions(OptionsRow);
        foreach (var button in Tools.Children.OfType<RadioButton>())
        {
            // As dicas dizem as teclas escolhidas nas configurações: "[select]" vira "1 ou V".
            if (button.ToolTip is string tip)
                button.ToolTip = EditorShortcuts.Tools.Aggregate(tip, (t, tool) => t.Replace($"[{tool.Id}]", EditorShortcuts.Describe(ToolShortcuts, tool.Id)));
            button.Checked += (_, _) =>
            {
                CommitText();
                _canvas.CancelPick();
                _canvas.Tool = Enum.Parse<EditorTool>((string)button.Tag);
                ShowToolOptions();
            };
        }
        _canvas.SelectionChanged += () =>
        {
            SyncBarToSelection();
            UpdateTextBar();
            UpdateToolOptions();
        };
        _canvas.AreaChanged += OnAreaChanged;
        foreach (var button in CropOptions.Children.OfType<RadioButton>())
            button.Checked += (_, _) => _canvas.CropRatio = ParseRatio((string)button.Tag);
        // Captura começa na seta (como no Shottr); arquivo aberto do PC, na seleção, para um clique
        // não desenhar nada (e arrastar mover a vista).
        SetTool(path is null || !NeedsOverwriteConfirmation(path) ? EditorTool.Arrow : EditorTool.Select);

        // Os botões não pegam o foco: com uma caixa de texto aberta, o índice dela ficaria velho depois do
        // desfazer (e o Enter gravaria o texto por cima de outra anotação). Confirma o texto antes, como as outras ações.
        UndoButton.Click += (_, _) =>
        {
            CommitText();
            _document.Undo();
        };
        RedoButton.Click += (_, _) =>
        {
            CommitText();
            _document.Redo();
        };
        CopyButton.Click += (_, _) => Copy();
        SaveButton.Click += (_, _) => SaveAndClose();
        TextButton.Click += (_, _) => CopyText();
        FrameButton.Click += (_, _) => OpenFramePanel();
        PrintButton.Click += (_, _) => PrintImage();
        OpenButton.Click += (_, _) => OpenDialog();
        PreviousButton.Click += (_, _) => Navigate(-1);
        NextButton.Click += (_, _) => Navigate(1);
        RotateLeftButton.Click += (_, _) => Rotate(clockwise: false);
        RotateRightButton.Click += (_, _) => Rotate(clockwise: true);
        FlipButton.Click += (_, _) => Flip(horizontal: true);
        FlipVerticalButton.Click += (_, _) => Flip(horizontal: false);
        ResizeButton.Click += (_, _) => AskResize();
        DeleteButton.Click += (_, _) => DeleteCurrentFile(confirm: true);
        RevealButton.Click += (_, _) => RevealFile();
        CopyPathButton.Click += (_, _) => CopyPath();
        TrimButton.Click += (_, _) => TrimBorders();
        AdjustButton.Click += (_, _) => AskAdjust();
        InfoButton.Click += (_, _) => ToggleInfo();
        CloseInfoButton.Click += (_, _) => ToggleInfo();
        FullScreenButton.Click += (_, _) => ToggleFullScreen();
        CapturedPointerButton.Click += (_, _) => ToggleCapturedPointer();
        Scroller.ContextMenu = BuildImageMenu();
        ZoomText.MouseLeftButtonUp += (_, _) =>
        {
            if (_fitMaxZoom is null)
                FitToWindow(maxZoom: 1);
            else
                SetZoom(1);
        };

        _canvas.TextRequested += BeginText;
        _canvas.ZoomChanged += UpdateStatus;
        _document.Changed += OnDocumentChanged;
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            UpdateStatus();
        };
        _animationTimer.Tick += (_, _) => StepAnimation();
        InitFrames();
        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Space)
                ReleaseSpace();
        };
        PreviewMouseDown += OnMouseSideButtons;
        Scroller.PreviewMouseWheel += OnMouseWheel;
        Scroller.PreviewMouseDown += OnPanStart;
        Scroller.MouseLeftButtonDown += OnOutsideDown;
        Scroller.PreviewMouseMove += OnPanMove;
        Scroller.PreviewMouseUp += (_, _) => EndPan();
        Scroller.LostMouseCapture += (_, _) => EndPan();
        Scroller.SizeChanged += (_, _) => Refit();
        TopBar.SizeChanged += (_, _) => UpdateCompactBar();
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        Drop += OnDrop;
        Deactivated += (_, _) => ReleaseSpace();
        SourceInitialized += (_, _) => UseDarkTitleBar();
        Loaded += (_, _) =>
        {
            UpdateCompactBar();
            FitToWindow(maxZoom: 1);
            _canvas.Focus();
            if (_restoredHint)
                ShowRestoredHint();
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _closed = true;
            RememberEdits();
            _prefetch = null;
            Pause();
            ReleaseSpace();
            EndPan();
        };
        StartFrames();
        UpdateStatus();
        UpdatePointerButton();
    }

    /// <summary>Pasta do "Salvar" quando a captura ainda não tem arquivo. O App mantém em dia com as configurações.</summary>
    public static string SaveFolder { get; set; } = AppPaths.DefaultSaveFolder;

    /// <summary>O que fechar o editor de uma captura com alterações faz (<see cref="AppSettings.EditorClose"/>).</summary>
    public static string CloseAction { get; set; } = AppSettings.CloseCopy;

    /// <summary>O OCR do editor junta as linhas quebradas no meio da frase.</summary>
    public static bool JoinOcrLines { get; set; } = true;

    /// <summary>Dicionário do OCR do editor (automático, português ou inglês).</summary>
    public static OcrLanguage OcrLanguage { get; set; } = OcrLanguage.Auto;

    /// <summary>A cor própria (a 7ª da barra), a mesma em todas as janelas; o App lembra entre as execuções.</summary>
    public static Color? CustomColor { get; set; }

    public static Action<Color>? CustomColorChanged { get; set; }

    /// <summary>"Copiar"; os testes trocam (para não mexer na área de transferência de quem usa o PC).</summary>
    internal static Action<BitmapSource, byte[]> SetClipboardImage { get; set; } = NativeClipboard.SetImage;

    /// <summary>"Copiar" num GIF animado: vai o arquivo; os testes trocam.</summary>
    internal static Action<IReadOnlyList<string>> SetClipboardFiles { get; set; } = NativeClipboard.SetFiles;

    /// <summary>Muda sempre que alguém copia algo; os testes trocam por um contador.</summary>
    internal static Func<uint> ClipboardVersion { get; set; } = NativeMethods.GetClipboardSequenceNumber;

    internal EditorDocument Document => _document;

    internal EditorCanvas Surface => _canvas;

    internal TextBox? ActiveTextBox => _typing?.Box;

    /// <summary>A barra do texto (estilo, fonte, negrito e tamanho).</summary>
    internal TextStyleBar TextStyle => _textBar;

    /// <summary>Onde fica e o tamanho da letra do texto em digitação (para os testes).</summary>
    internal (Point Position, double Size) TypedText => _typing is { } typing ? (typing.Position, typing.Size) : default;

    internal bool HasUnsavedChanges => _document.Version != _cleanVersion;

    /// <summary>Troca a Lixeira nos testes (para não mandar arquivos de teste para a Lixeira de verdade).</summary>
    internal static Action<string> Recycle { get; set; } = ImageFiles.MoveToRecycleBin;

    /// <summary>"Mostrar no Explorer"; os testes trocam (para não abrir janelas na tela).</summary>
    internal static Action<string> Reveal { get; set; } = CaptureOutput.RevealInExplorer;

    /// <summary>"Copiar caminho"; os testes trocam (para não mexer na área de transferência de quem usa o PC).</summary>
    internal static Action<string> SetClipboardText { get; set; } = Clipboard.SetText;

    /// <summary>"Imprimir": a janela de impressão do Windows; os testes trocam (para não abrir janelas nem imprimir).</summary>
    internal static Func<BitmapSource, string, bool> Print { get; set; } = ImagePrinting.Print;


    /// <summary>
    /// Cria sem mostrar (os testes posicionam fora da tela antes do Show). <paramref name="pointer"/>: o ponteiro do
    /// mouse gravado na captura (<paramref name="image"/> é a captura sem ele); <paramref name="pointerInFile"/>: o
    /// arquivo e a área de transferência já saíram com ele (as configurações pedem), então ele já começa aparecendo.
    /// </summary>
    internal static EditorWindow Create(BitmapSource image, string? path, PointerShot? pointer = null, bool pointerInFile = false) =>
        new(ImagePixels.From(image), path, null, pointer: pointer, pointerInFile: pointerInFile);

    internal static EditorWindow Create(LoadedImage image) => new(image.Pixels, image.Path, image.Metadata, image.Animation, image.Pages);

    public static void Open(BitmapSource image, string? path, PointerShot? pointer = null, bool pointerInFile = false) =>
        Present(Create(image, path, pointer, pointerInFile));

    /// <summary>Abre um arquivo do PC. Se ele já está aberto num editor, traz essa janela para a frente.</summary>
    public static void OpenFile(string path)
    {
        var full = Path.GetFullPath(path);
        if (!ShowIfOpen(full))
            Present(Create(ImageFiles.Load(full)));
    }

    /// <summary>Os editores abertos; os testes trocam (sem o App, não há a lista de janelas).</summary>
    internal static Func<IEnumerable<EditorWindow>> OpenEditors { get; set; } = () => Application.Current?.Windows.OfType<EditorWindow>() ?? [];

    /// <summary>
    /// Se o arquivo já está em outro editor, traz essa janela para a frente: em duas ao mesmo tempo, a última a salvar
    /// apagaria as anotações da outra.
    /// </summary>
    private static bool ShowIfOpen(string path, EditorWindow? except = null)
    {
        var full = Path.GetFullPath(path);
        if (OpenEditors().FirstOrDefault(w => w != except && string.Equals(w._document.Path, full, StringComparison.OrdinalIgnoreCase)) is not { } open)
            return false;
        if (open.WindowState == WindowState.Minimized)
            open.WindowState = WindowState.Normal;
        BringToFront(open);
        open.ShowHint($"{Path.GetFileName(full)} já estava aberta nesta janela");
        return true;
    }

    /// <summary>
    /// Arquivos fora da pasta das capturas (e da temporária) são fotos e imagens do PC: o primeiro
    /// "Salvar" por cima pede confirmação.
    /// </summary>
    internal static bool NeedsOverwriteConfirmation(string path) =>
        !IsInside(path, SaveFolder) && !IsInside(path, Path.GetTempPath());

    private static bool IsInside(string path, string folder)
    {
        var prefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void Present(EditorWindow window)
    {
        window.Show();
        BringToFront(window);
        var path = window._document.Path;
        Log.Info($"Editor aberto: {window._document.Pixels.Width}x{window._document.Pixels.Height}{(path is null ? "" : $", {path}")}");
    }

    private static void BringToFront(Window window)
    {
        // Sem ter recebido o último clique ou tecla (ex.: aberto pela linha de comando), o Windows
        // recusa o Activate. Passar por "sempre no topo" pelo menos traz a janela para a frente.
        if (!window.Activate())
        {
            window.Topmost = true;
            window.Topmost = false;
        }
    }

    /// <summary>Fecha descartando as alterações, sem perguntar.</summary>
    internal void CloseWithoutSaving()
    {
        _cleanVersion = _document.Version; // só a versão: a edição guardada continua a última aceita, não a descartada
        _openedVersion = _document.Version; // nem o "Copiar e salvar" grava o que foi descartado
        Close();
    }

    // Edições guardadas: reabrir uma captura com as anotações editáveis (EditSessions)

    /// <summary>
    /// Captura da pasta das capturas, com o arquivo no disco: só ela guarda a edição ao sair. Fotos do PC e as
    /// cópias temporárias do arrastar ficam de fora.
    /// </summary>
    private bool KeepsEdits => _document.Path is { } path && !_document.IsAnimated && IsInside(path, SaveFolder) && File.Exists(path);

    /// <summary>
    /// Logo depois de abrir um arquivo: se ele tem uma edição guardada (de quando o editor fechou) e não mudou
    /// por fora, volta com as anotações editáveis. True se voltou.
    /// </summary>
    private bool RestoreEdits(bool allowed = true)
    {
        _filePixels = _document.Pixels;
        _cleanState = null;
        _cleanMatchesFile = false;
        if (!allowed || !KeepsEdits || EditSessions.Find(_document.Path!, _filePixels) is not { } saved)
            return false;
        _document.Restore(saved.Snapshot);
        _cleanState = saved.Snapshot;
        _cleanMatchesFile = saved.FileMatches;
        _cleanVersion = _document.Version;
        // Arquivo sem as anotações (só copiadas ao fechar): salvar ou arrastar precisa gerar a imagem de novo.
        _savedVersion = saved.FileMatches ? _document.Version : -1;
        Log.Info($"Editor: edição guardada de {_document.Path} de volta ({saved.Snapshot.Annotations.Count} anotações)");
        return true;
    }

    private void ShowRestoredHint()
    {
        var count = _document.Annotations.Count;
        var what = count switch { 0 => "A última edição voltou", 1 => "A anotação da última edição voltou", _ => $"As {count} anotações da última edição voltaram" };
        ShowHint($"{what}, editável  ·  Ctrl+Z mostra a captura sem ela{(count > 1 ? "s" : "")}", seconds: 5);
    }

    /// <summary>A versão de agora foi aceita (copiada, salva ou arrastada): é ela que fica guardada ao sair.</summary>
    private void MarkClean()
    {
        _cleanVersion = _document.Version;
        _cleanState = _document.Snapshot();
        _cleanMatchesFile = _document.Version == _savedVersion;
    }

    /// <summary>Ao fechar ou trocar de imagem: guarda a última versão aceita (ou esquece, se ela não tem mais edição).</summary>
    private void RememberEdits()
    {
        if (_cleanState is not { } state || !KeepsEdits)
            return;
        var path = _document.Path!;
        if (state.HasEdits(_filePixels))
            EditSessions.Remember(path, state, _cleanMatchesFile);
        else
            EditSessions.Forget(path);
        _cleanState = null;
    }

    // O ponteiro do mouse gravado na captura

    /// <summary>O ponteiro da captura está na imagem agora (como anotação: move, muda de tamanho, sai com Delete).</summary>
    internal bool ShowsCapturedPointer => _document.Annotations.Any(a => a is PointerAnnotation { Captured: true });

    /// <summary>
    /// Ao abrir uma imagem: o ponteiro gravado na captura, se houver (o que veio junto, o que uma edição guardada
    /// trouxe, ou o das últimas capturas salvas sem ele). Com <paramref name="inFile"/>, o arquivo já saiu com o
    /// ponteiro: ele começa aparecendo, e a base sem ele passa a ser uma edição (para esconder e guardar assim).
    /// </summary>
    private void OfferPointer(PointerShot? shot, bool inFile)
    {
        _capturedPointer = _document.Annotations.OfType<PointerAnnotation>().FirstOrDefault(p => p.Captured);
        if (_capturedPointer is null && (shot ?? PointerShots.For(_document.Path)) is { } found)
            _capturedPointer = PointerAnnotation.From(found);
        if (shot is null || !inFile || _capturedPointer is null)
            return;
        if (!ShowsCapturedPointer)
        {
            // Sem a edição guardada (desligada nas configurações, ou sem arquivo): o ponteiro entra aqui, como o arquivo está.
            _document.Add(_capturedPointer);
            _cleanVersion = _document.Version;
            if (_document.Path is not null)
                _savedVersion = _document.Version;
        }
        _filePixels = null;    // o arquivo tem o ponteiro: a captura sem ele já é uma edição a guardar
        _restoredHint = false; // a "edição" que voltou é só o ponteiro, que estava ali
    }

    /// <summary>Ctrl+M, o botão da barra de baixo ou o clique direito: mostra ou esconde o ponteiro da captura.</summary>
    internal void ToggleCapturedPointer()
    {
        CommitText();
        var shown = Enumerable.Range(0, _document.Annotations.Count)
            .Where(i => _document.Annotations[i] is PointerAnnotation { Captured: true }).ToArray();
        if (shown.Length > 0)
        {
            // Volta depois como estava (movido, maior): o desfazer também traz.
            _capturedPointer = (PointerAnnotation)_document.Annotations[shown[0]];
            _canvas.Select(null);
            _document.RemoveMany(shown);
        }
        else if (_capturedPointer is { } pointer)
        {
            _document.Add(pointer with { Clipped = false, Frames = null });
            _canvas.Select(_document.Annotations.Count - 1);
        }
        else
        {
            ShowHint("Esta imagem não tem o ponteiro do mouse gravado  ·  a ferramenta do ponteiro (U) põe uma seta", seconds: 4);
        }
        UpdatePointerButton();
    }

    private void UpdatePointerButton()
    {
        var on = ShowsCapturedPointer;
        if (on)
            _capturedPointer = _document.Annotations.OfType<PointerAnnotation>().First(p => p.Captured);
        CapturedPointerButton.Visibility = on || _capturedPointer is not null ? Visibility.Visible : Visibility.Collapsed;
        CapturedPointerIcon.Fill = on ? Brushes.White : null;
        CapturedPointerButton.ToolTip = on
            ? "Esconder o ponteiro do mouse da captura (Ctrl+M)"
            : "Mostrar o ponteiro do mouse como estava na hora da captura (Ctrl+M) · depois ele move e muda de tamanho como as anotações";
    }

    // Ferramentas, cores e tamanhos

    private void SetTool(EditorTool tool)
    {
        var button = Tools.Children.OfType<RadioButton>().First(b => (string)b.Tag == tool.ToString());
        button.IsChecked = true;
    }

    /// <summary>
    /// A linha das opções, para a ferramenta escolhida. As cores e as espessuras ficam sempre no mesmo lugar; só o
    /// recorte põe as proporções e o "Aparar bordas" no lugar delas, e o texto, o estilo e a letra no lugar das espessuras.
    /// </summary>
    private void ShowToolOptions()
    {
        var crop = _canvas.Tool == EditorTool.Crop;
        Swatches.Visibility = SizesSeparator.Visibility = crop ? Visibility.Collapsed : Visibility.Visible;
        CropOptions.Visibility = crop ? Visibility.Visible : Visibility.Collapsed;
        UpdateTextBar();
        UpdateToolOptions();
    }

    /// <summary>Os botões de ferramenta e de ação da linha das opções são mais baixos que os da barra de cima.</summary>
    private static void LowerOptions(Panel panel)
    {
        foreach (var child in panel.Children)
        {
            if (child is Panel inner)
                LowerOptions(inner);
            else if (child is System.Windows.Controls.Primitives.ButtonBase button)
                button.Height = 28;
        }
    }

    /// <summary>
    /// As cores e as espessuras que a ferramenta (ou a selecionada) não usa ficam apagadas, sem sair do lugar: a tarja,
    /// a borracha e o holofote não têm cor; o marca-texto, a borracha e a tarja não têm tamanho.
    /// </summary>
    private void UpdateColorsAndSizes()
    {
        var selected = _canvas.SelectedAnnotations;
        var tool = _canvas.Tool;
        var probe = Color.FromRgb(1, 2, 3);
        var color = _typing is not null || (selected.Count > 0
            ? selected.Any(a => !ReferenceEquals(a.WithColor(probe), a))
            : tool is not (EditorTool.Pixelate or EditorTool.Erase or EditorTool.Spotlight));
        var size = selected.Count > 0
            ? selected.Any(a => !ReferenceEquals(a.WithSize(0), a))
            : tool is not (EditorTool.Highlight or EditorTool.Erase) && (tool != EditorTool.Pixelate || _canvas.HideMode != HideMode.Solid);
        static void Dim(Panel panel, bool on)
        {
            panel.IsEnabled = on;
            panel.Opacity = on ? 1 : 0.3;
        }
        Dim(Swatches, color);
        Dim(Sizes, size);
    }

    /// <summary>À direita da linha das opções: o nome da ferramenta e o que as teclas fazem com ela.</summary>
    private void UpdateToolHint()
    {
        var tool = _canvas.Tool;
        var tip = tool switch
        {
            EditorTool.Select when _canvas.Selection.Count > 0 => "Shift + clique soma outra  ·  Alt + arrastar duplica  ·  Delete apaga",
            EditorTool.Select => "clique numa anotação, ou arraste no vazio para marcar um trecho",
            EditorTool.Arrow => "Shift: ângulos de 45°",
            EditorTool.Rectangle => "Shift: quadrado  ·  Ctrl + clique: em volta de um botão ou campo",
            EditorTool.Ellipse => "Shift: círculo  ·  Ctrl + clique: em volta de um botão ou campo",
            EditorTool.Pen => "Shift: traço reto",
            EditorTool.Text => "Shift + Enter quebra a linha",
            EditorTool.Highlight or EditorTool.Erase or EditorTool.Spotlight => "Ctrl + clique: a área de uma cor",
            EditorTool.Pixelate => "Ctrl + clique: um campo inteiro",
            EditorTool.Counter => "cada clique põe o próximo número",
            EditorTool.Ruler => "clique no começo e no fim do que quer medir  ·  Shift: reta  ·  Esc desiste",
            EditorTool.Magnifier => "arraste sobre o que quer ampliar",
            EditorTool.Pointer => "clique onde a ponta deve ficar",
            EditorTool.Crop => "Shift: quadrado  ·  Ctrl + clique: a área de uma cor",
            _ => "",
        };
        var name = tool == EditorTool.Arrow && _canvas.ArrowEnds == ArrowEnds.Line ? "Linha" : EditorShortcuts.Tools.First(t => t.Tool == tool).Label;
        ToolHint.Inlines.Clear();
        ToolHint.Inlines.Add(new System.Windows.Documents.Run(name) { Foreground = Foreground, FontWeight = FontWeights.SemiBold });
        ToolHint.Inlines.Add(new System.Windows.Documents.Run("   " + tip));
    }

    // Opções de cada ferramenta: pontas da seta, preenchimento, pixelizar ou desfocar, número do contador

    private readonly List<(RadioButton Button, ArrowEnds Ends)> _arrowOptions = [];
    private readonly List<(RadioButton Button, ShapeFill Fill)> _fillOptions = [];
    private RadioButton? _solidOption, _pixelateOption, _blurOption;
    private System.Windows.Controls.Primitives.ToggleButton? _textOnlyOption;
    private TextBlock? _counterNumber;
    private readonly List<(RadioButton Button, PointerLook Look)> _pointerOptions = [];
    private OpacityOptions? _imageOptions;

    private void BuildToolOptions()
    {
        _syncingBar = true; // marcar as opções iniciais não é escolher nada
        try
        {
            AddToolOptions();
        }
        finally
        {
            _syncingBar = false;
        }
    }

    private void AddToolOptions()
    {
        RadioButton Option(Panel panel, string group, string tip, UIElement icon, Action chosen)
        {
            var button = new RadioButton { GroupName = group, Style = (Style)FindResource("ToolButton"), ToolTip = tip, Content = icon };
            button.Checked += (_, _) =>
            {
                if (!_syncingBar)
                    chosen();
            };
            panel.Children.Add(button);
            return button;
        }
        System.Windows.Shapes.Path Icon(string data, bool filled = false, double opacity = 1) => new()
        {
            Style = (Style)FindResource("Icon"),
            Data = Geometry.Parse(data),
            Fill = filled ? new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), 255, 255, 255)) : null,
        };

        (ArrowEnds Ends, string Tip, string Data)[] ends =
        [
            (ArrowEnds.One, "Uma ponta", "M4.5,15.5 L15,5 M8.5,5 L15,5 L15,11.5"),
            (ArrowEnds.Both, "Duas pontas", "M5,15 L15,5 M9.5,5 L15,5 L15,10.5 M5,9.5 L5,15 L10.5,15"),
            (ArrowEnds.Line, "Linha, sem ponta (L)", "M4.5,15.5 L15.5,4.5"),
        ];
        foreach (var (value, tip, data) in ends)
            _arrowOptions.Add((Option(ArrowOptions, "ArrowEnds", tip, Icon(data), () => SetArrowEnds(value)), value));
        _arrowOptions[0].Button.IsChecked = true;

        (ShapeFill Fill, string Tip, double Opacity)[] fills =
        [
            (ShapeFill.None, "Só o contorno", 0),
            (ShapeFill.Solid, "Cheio: tapa o que está embaixo", 1),
            (ShapeFill.Translucent, "Translúcido: o que está embaixo aparece", 0.35),
        ];
        foreach (var (value, tip, opacity) in fills)
        {
            var icon = Icon("M3.5,5.5 L16.5,5.5 L16.5,14.5 L3.5,14.5 Z", filled: opacity > 0, opacity);
            _fillOptions.Add((Option(FillOptions, "ShapeFill", tip, icon, () => SetFill(value)), value));
        }
        _fillOptions[0].Button.IsChecked = true;

        _solidOption = Option(HideOptions, "HideMode", "Tarja: cobre tudo com uma cor só, a forma segura de esconder dados",
            Icon("M2,6 H18 V14 H2 Z", filled: true), () => SetHideMode(HideMode.Solid));
        _pixelateOption = Option(HideOptions, "HideMode", "Pixelizar: efeito visual; um texto curto pode ser recuperado (para dados, use a tarja)",
            Icon("M3,3 H8 V8 H3 Z M12,3 H17 V8 H12 Z M8,8 H12 V12 H8 Z M3,12 H8 V17 H3 Z M12,12 H17 V17 H12 Z", filled: true), () => SetHideMode(HideMode.Pixelate));
        var blurIcon = new System.Windows.Shapes.Ellipse
        {
            Width = 16,
            Height = 16,
            Fill = new RadialGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255)),
        };
        _blurOption = Option(HideOptions, "HideMode", "Desfocar: efeito visual; um texto pode ser recuperado (para dados, use a tarja)", blurIcon, () => SetHideMode(HideMode.Blur));
        _solidOption.IsChecked = true;
        _textOnlyOption = new System.Windows.Controls.Primitives.ToggleButton
        {
            Style = (Style)FindResource("ToggleTool"),
            ToolTip = "Só o texto: esconde as letras e deixa o fundo como está",
            Content = new TextBlock { Text = "Aa", Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold },
        };
        _textOnlyOption.Checked += (_, _) => SetTextOnly(true);
        _textOnlyOption.Unchecked += (_, _) => SetTextOnly(false);
        _textOnlyOption.Visibility = Visibility.Collapsed; // a tarja cobre tudo
        HideOptions.Children.Add(_textOnlyOption);

        Button Step(string glyph, string tip, int delta)
        {
            var button = new Button
            {
                Style = (Style)FindResource("BarButton"),
                ToolTip = tip,
                Content = new TextBlock { Style = (Style)FindResource("Glyph"), FontSize = 11, Text = glyph },
            };
            button.Click += (_, _) => StepCounter(delta);
            return button;
        }
        CounterOptions.Children.Add(Step("", "Número um a menos", -1));
        _counterNumber = new TextBlock
        {
            MinWidth = 24,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            ToolTip = "O número do próximo contador (ou do selecionado)",
        };
        CounterOptions.Children.Add(_counterNumber);
        CounterOptions.Children.Add(Step("", "Número um a mais", 1));

        (PointerLook Look, string Tip, Brush? Fill, bool Ring)[] looks =
        [
            (PointerLook.White, "Seta branca, a do Windows", Brushes.White, false),
            (PointerLook.Black, "Seta preta com contorno branco", new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), false),
            (PointerLook.Colored, "Seta na cor escolhida, com contorno branco", new SolidColorBrush(EditorPalette.Swatches[0]), false),
            (PointerLook.Click, "Seta com um anel na ponta, na cor escolhida: \"clique aqui\"", Brushes.White, true),
        ];
        foreach (var (look, tip, fill, ring) in looks)
        {
            var icon = new Grid { Width = 20, Height = 20 };
            if (ring)
                icon.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Stroke = Brushes.White,
                    StrokeThickness = 1.3,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(1, -2, 0, 0),
                });
            var arrow = Icon("M6,3 L6,16 L9.2,12.9 L11.4,17.6 L13.4,16.7 L11.2,12.1 L15.5,12.1 Z");
            arrow.Fill = fill;
            arrow.StrokeThickness = 1.2;
            icon.Children.Add(arrow);
            _pointerOptions.Add((Option(PointerOptions, "PointerLook", tip, icon, () => SetPointerLook(look)), look));
        }
        _pointerOptions[0].Button.IsChecked = true;

        _imageOptions = new OpacityOptions(this, ImageOptions);
        _imageOptions.Picked += SetImageOpacity;
    }

    /// <summary>Que opções aparecem: as da anotação selecionada, se ela tem; senão, as da ferramenta.</summary>
    private void UpdateToolOptions()
    {
        var all = _canvas.SelectedAnnotations;
        var selected = all.Count > 0 ? all[0] : null;
        var tool = _canvas.Tool;
        bool Each(Func<Annotation, bool> kind) => all.Count > 0 && all.All(kind);
        var arrow = Each(a => a is ArrowAnnotation or LineAnnotation) || (selected is null && tool == EditorTool.Arrow);
        var fill = Each(a => a is RectangleAnnotation or EllipseAnnotation) || (selected is null && tool is EditorTool.Rectangle or EditorTool.Ellipse);
        var hide = Each(a => a is RedactAnnotation or PixelateAnnotation or BlurAnnotation) || (selected is null && tool == EditorTool.Pixelate);
        var counter = (all.Count == 1 && selected is CounterAnnotation) || (selected is null && tool == EditorTool.Counter);
        var pointer = Each(a => a is PointerAnnotation { Captured: false }) || (selected is null && tool == EditorTool.Pointer);
        var images = Each(a => a is ImageAnnotation);
        ArrowOptions.Visibility = arrow ? Visibility.Visible : Visibility.Collapsed;
        FillOptions.Visibility = fill ? Visibility.Visible : Visibility.Collapsed;
        HideOptions.Visibility = hide ? Visibility.Visible : Visibility.Collapsed;
        CounterOptions.Visibility = counter ? Visibility.Visible : Visibility.Collapsed;
        PointerOptions.Visibility = pointer ? Visibility.Visible : Visibility.Collapsed;
        ImageOptions.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        if (images)
            _imageOptions?.Show(OpacityOptions.CommonOf(all));
        ToolOptions.Visibility = (arrow || fill || hide || counter || pointer || images) && tool != EditorTool.Crop ? Visibility.Visible : Visibility.Collapsed;
        if (counter && _counterNumber is not null)
            _counterNumber.Text = (selected is CounterAnnotation c ? c.Number : _canvas.NextCounterNumber).ToString(CultureInfo.InvariantCulture);
        UpdateColorsAndSizes();
        UpdateToolHint();
    }

    private double _labelsWidth, _printWidth, _ocrWidth; // medidos enquanto apareciam

    /// <summary>
    /// Tela estreita (um notebook com o Windows ampliado; na largura mínima de sempre cabe tudo): primeiro "Copiar" e
    /// "Salvar" ficam só com o ícone; se ainda falta espaço, saem da barra o Imprimir (Ctrl+P e o clique direito
    /// continuam) e depois o Copiar texto (Ctrl+Shift+C). Com espaço, tudo volta. As opções da ferramenta ficam na
    /// linha de baixo desde a 2.15.0: trocar de ferramenta não mexe nesta barra.
    /// </summary>
    private void UpdateCompactBar()
    {
        if (!IsLoaded)
            return;
        static double Natural(Panel panel) => panel.Children.OfType<UIElement>().Sum(c => c.DesiredSize.Width);
        if (CopyLabel.Visibility == Visibility.Visible)
            _labelsWidth = CopyLabel.DesiredSize.Width + SaveLabel.DesiredSize.Width;
        if (PrintButton.Visibility == Visibility.Visible)
            _printWidth = PrintButton.DesiredSize.Width;
        if (TextButton.Visibility == Visibility.Visible)
            _ocrWidth = TextButton.DesiredSize.Width;
        var full = Natural(LeftBar) + Natural(RightBar)
            + (CopyLabel.Visibility == Visibility.Visible ? 0 : _labelsWidth)
            + (PrintButton.Visibility == Visibility.Visible ? 0 : _printWidth)
            + (TextButton.Visibility == Visibility.Visible ? 0 : _ocrWidth);
        var excess = full + TopBar.Padding.Left + TopBar.Padding.Right - TopBar.ActualWidth;
        static Visibility Fits(ref double excess, double width)
        {
            if (excess <= 0)
                return Visibility.Visible;
            excess -= width;
            return Visibility.Collapsed;
        }
        CopyLabel.Visibility = SaveLabel.Visibility = Fits(ref excess, _labelsWidth);
        PrintButton.Visibility = Fits(ref excess, _printWidth);
        TextButton.Visibility = Fits(ref excess, _ocrWidth);
    }

    internal void SetArrowEnds(ArrowEnds ends)
    {
        _canvas.ArrowEnds = ends;
        SyncOption(_arrowOptions, ends);
        // A selecionada troca de tipo: seta ↔ linha, uma ↔ duas pontas (a curva só existe na seta).
        ChangeSelected(a => AnnotationStyle.WithEnds(a, ends));
        UpdateToolHint(); // "Seta" ou "Linha"
    }

    internal void SetFill(ShapeFill fill)
    {
        _canvas.Fill = fill;
        SyncOption(_fillOptions, fill);
        ChangeSelected(a => a switch
        {
            RectangleAnnotation r => r with { Fill = fill },
            EllipseAnnotation e => e with { Fill = fill },
            _ => a,
        });
    }

    internal void SetHideMode(HideMode mode)
    {
        _canvas.HideMode = mode;
        SyncHideOptions();
        ChangeSelected(a => WithHideMode(a, mode));
        UpdateColorsAndSizes(); // a tarja não tem intensidade
    }

    /// <summary>A anotação de esconder em outro modo, no mesmo lugar. A intensidade acompanha: o mesmo nível da barra.</summary>
    private Annotation WithHideMode(Annotation item, HideMode mode)
    {
        if (item is not (RedactAnnotation or PixelateAnnotation or BlurAnnotation) || ModeOf(item) == mode)
            return item;
        var rect = ((BoxAnnotation)item).Rect;
        var level = AnnotationStyle.LevelOf(item) ?? _canvas.SizeLevel;
        var textOnly = item switch { PixelateAnnotation p => p.TextOnly, BlurAnnotation b => b.TextOnly, _ => _canvas.TextOnly };
        return mode switch
        {
            HideMode.Pixelate => new PixelateAnnotation(rect, EditorPalette.Block[level], textOnly),
            HideMode.Blur => new BlurAnnotation(rect, EditorPalette.BlurRadius[level], textOnly),
            _ => new RedactAnnotation(rect, RedactAnnotation.DefaultColor),
        };
    }

    private static HideMode ModeOf(Annotation item) => item switch
    {
        PixelateAnnotation => HideMode.Pixelate,
        BlurAnnotation => HideMode.Blur,
        _ => HideMode.Solid,
    };

    internal void SetTextOnly(bool textOnly)
    {
        if (_syncingBar)
            return;
        _canvas.TextOnly = textOnly;
        SyncHideOptions();
        ChangeSelected(a => a switch
        {
            PixelateAnnotation p => p with { TextOnly = textOnly },
            BlurAnnotation b => b with { TextOnly = textOnly },
            _ => a,
        });
    }

    /// <summary>A opacidade das imagens coladas selecionadas (1 = opaca).</summary>
    internal void SetImageOpacity(double opacity)
    {
        opacity = ImageAnnotation.ClampOpacity(opacity);
        _imageOptions?.Show(opacity);
        ChangeSelected(a => a is ImageAnnotation image ? image with { Opacity = opacity } : a);
    }

    internal void SetPointerLook(PointerLook look)
    {
        _canvas.PointerLook = look;
        SyncOption(_pointerOptions, look);
        ChangeSelected(a => a is PointerAnnotation { Captured: false } p ? p with { Look = look } : a);
    }

    /// <summary>+1 ou −1 no número: o do contador selecionado, ou o do próximo.</summary>
    internal void StepCounter(int delta)
    {
        if (_canvas.SelectedAnnotation is CounterAnnotation counter)
            ChangeSelected(_ => counter with { Number = Math.Clamp(counter.Number + delta, 0, 999) });
        else
            _canvas.NextCounter = Math.Clamp(_canvas.NextCounterNumber + delta, 0, 999);
        UpdateToolOptions();
    }

    private void SyncOption<T>(List<(RadioButton Button, T Value)> options, T value)
    {
        var syncing = _syncingBar;
        _syncingBar = true;
        try
        {
            foreach (var (button, option) in options)
                button.IsChecked = EqualityComparer<T>.Default.Equals(option, value);
        }
        finally
        {
            _syncingBar = syncing;
        }
    }

    private void SyncHideOptions()
    {
        var syncing = _syncingBar;
        _syncingBar = true;
        try
        {
            _solidOption!.IsChecked = _canvas.HideMode == HideMode.Solid;
            _pixelateOption!.IsChecked = _canvas.HideMode == HideMode.Pixelate;
            _blurOption!.IsChecked = _canvas.HideMode == HideMode.Blur;
            _textOnlyOption!.IsChecked = _canvas.TextOnly;
            _textOnlyOption.Visibility = _canvas.HideMode == HideMode.Solid ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _syncingBar = syncing;
        }
    }

    // Barra do texto: estilo, fonte, negrito e tamanho

    private void BuildTextBar()
    {
        _textBar = new TextStyleBar(this, TextLooks, FontButton, FontLabel, BoldButton, TextSizePanel, _textLook, _textFont, _textBold,
            EditorPalette.TextSize[_canvas.SizeLevel]);
        _textBar.Changed += ApplyTextStyle;
        _textBar.SizePicked += ApplyTextSize;
        _textBar.SizeFieldLeft += OnTextSizeFieldLeft;
    }

    /// <summary>O tamanho da letra dos próximos textos (o da barra do texto).</summary>
    internal double TextSize => _textBar.Size;

    /// <summary>Muda o tamanho da letra como o campo da barra: vale para o texto sendo digitado, ou para os selecionados, e para os próximos.</summary>
    internal void SetTextSize(double size) => _textBar.PickSize(size);

    private void ApplyTextSize(double size)
    {
        if (_syncingBar)
            return;
        if (_typing is { } typing)
        {
            typing.Size = size;
            typing.Restyle();
        }
        else
        {
            ChangeSelected(a => a is TextAnnotation text ? text with { FontSize = size } : a);
        }
        // Os botões de espessura mostram o nível mais perto, sem mudar nada.
        _syncingBar = true;
        try
        {
            SetSize(AnnotationStyle.LevelOf(new TextAnnotation(default, "", default, size)) ?? _canvas.SizeLevel);
        }
        finally
        {
            _syncingBar = false;
        }
    }

    /// <summary>Saiu do campo do tamanho: o foco volta à caixa de digitação (Enter, Esc) ou o texto é confirmado (clicou em outro lugar).</summary>
    private void OnTextSizeFieldLeft(IInputElement? focus)
    {
        if (_typing is { } typing)
        {
            if (focus is null)
                typing.Box.Focus();
            else if (!ReferenceEquals(focus, typing.Box))
                CommitText();
        }
        else if (focus is null)
        {
            _canvas.Focus();
        }
    }

    /// <summary>Com textos selecionados (só textos), ou com a ferramenta de texto e nada selecionado, − e + mudam a letra.</summary>
    private bool TextSizeKeys
    {
        get
        {
            var selected = _canvas.SelectedAnnotations;
            return selected.Count > 0 ? selected.All(a => a is TextAnnotation) : _canvas.Tool == EditorTool.Text;
        }
    }

    /// <summary>Muda estilo, fonte ou negrito: vale para o texto sendo digitado, ou para o texto selecionado, e para os próximos.</summary>
    internal void SetTextStyle(TextLook? look = null, string? font = null, bool? bold = null) => _textBar.Pick(look, font, bold);

    private void ApplyTextStyle()
    {
        _textLook = _textBar.Look;
        _textFont = _textBar.Font;
        _textBold = _textBar.Bold;
        if (_syncingBar)
            return;
        if (_typing is { } typing)
        {
            typing.Look = _textLook;
            typing.Font = _textFont;
            typing.Bold = _textBold;
            typing.Restyle();
        }
        else
        {
            ChangeSelected(a => a is TextAnnotation text ? text with { Look = _textLook, Font = _textFont, Bold = _textBold } : a);
        }
    }

    /// <summary>A barra passa a mostrar o estilo deste texto (sem mudar nada).</summary>
    private void ShowTextStyle(TextAnnotation text)
    {
        _textBar.Show(text.Look, text.Font, text.Bold);
        _textBar.ShowSize(text.FontSize);
        (_textLook, _textFont, _textBold) = (text.Look, text.Font, text.Bold);
    }

    /// <summary>O estilo e a letra aparecem no lugar das espessuras com a ferramenta de texto, digitando ou com um texto selecionado.</summary>
    private void UpdateTextBar()
    {
        var texts = _canvas.SelectedAnnotations;
        var show = _canvas.Tool == EditorTool.Text || _typing is not null || (texts.Count > 0 && texts.All(a => a is TextAnnotation));
        var crop = _canvas.Tool == EditorTool.Crop;
        TextBar.Visibility = show && !crop ? Visibility.Visible : Visibility.Collapsed;
        Sizes.Visibility = show || crop ? Visibility.Collapsed : Visibility.Visible;
        UpdateColorsAndSizes(); // digitando, a cor vale para o texto
    }

    /// <summary>"4:3" → 4/3; "" (livre) → null.</summary>
    private static double? ParseRatio(string tag) =>
        tag.Split(':') is [var width, var height] ? double.Parse(width, CultureInfo.InvariantCulture) / double.Parse(height, CultureInfo.InvariantCulture) : null;

    internal void SetColor(int index) => ((RadioButton)Swatches.Children[index]).IsChecked = true;

    private void SetSize(int level) => ((RadioButton)Sizes.Children[Math.Clamp(level, 0, Sizes.Children.Count - 1)]).IsChecked = true;

    private RadioButton? _customSwatch;

    private void BuildSwatches()
    {
        for (var i = 0; i < EditorPalette.Swatches.Length; i++)
        {
            var color = EditorPalette.Swatches[i];
            var button = new RadioButton
            {
                GroupName = "Color",
                Style = (Style)FindResource("Swatch"),
                Background = new SolidColorBrush(color),
                ToolTip = $"Cor ({i + 1})",
                IsChecked = i == 0,
            };
            button.Checked += (_, _) => UseColor(color);
            Swatches.Children.Add(button);
        }

        // A 7ª: a cor própria, pegada da imagem (Tab) ou escolhida no painel. Clicar nela de novo abre o painel.
        var custom = new RadioButton
        {
            GroupName = "Color",
            Style = (Style)FindResource("Swatch"),
            Background = CustomColor is { } saved ? new SolidColorBrush(saved) : Rainbow(),
            ToolTip = "Cor própria (7) · clique para escolher: mais cores, código #RRGGBB ou pegar da imagem · Tab pega a cor que está sob o mouse",
        };
        var wasChecked = false;
        custom.PreviewMouseLeftButtonDown += (_, _) => wasChecked = custom.IsChecked == true;
        custom.Checked += (_, _) =>
        {
            if (CustomColor is { } color)
                UseColor(color);
        };
        custom.Click += (_, _) =>
        {
            if (wasChecked || CustomColor is null)
                OpenColorPanel();
        };
        _customSwatch = custom;
        Swatches.Children.Add(custom);
    }

    /// <summary>A amostra da 7ª cor antes de escolherem uma: o arco-íris diz "mais cores".</summary>
    private static LinearGradientBrush Rainbow()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        Color[] hues = [Color.FromRgb(0xE5, 0x39, 0x35), Color.FromRgb(0xFD, 0xD8, 0x35), Color.FromRgb(0x43, 0xA0, 0x47), Color.FromRgb(0x1E, 0x88, 0xE5), Color.FromRgb(0x8E, 0x24, 0xAA)];
        for (var i = 0; i < hues.Length; i++)
            brush.GradientStops.Add(new GradientStop(hues[i], i / (double)(hues.Length - 1)));
        brush.Freeze();
        return brush;
    }

    /// <summary>Uma cor da barra foi escolhida: digitando, vale para o texto; com uma anotação selecionada, para ela também.</summary>
    private void UseColor(Color color)
    {
        _canvas.Color = color;
        if (_syncingBar)
            return;
        if (_typing is { } typing)
        {
            typing.Color = color;
            typing.Restyle();
        }
        else
        {
            ChangeSelected(a => a.WithColor(color));
        }
    }

    /// <summary>A 7ª cor passa a ser <paramref name="color"/>, fica escolhida e vale para a selecionada.</summary>
    internal void SetCustomColor(Color color)
    {
        CustomColor = color;
        CustomColorChanged?.Invoke(color);
        _customSwatch!.Background = new SolidColorBrush(color);
        if (_customSwatch.IsChecked == true)
            UseColor(color);
        else
            _customSwatch.IsChecked = true;
    }

    /// <summary>Marca na barra a amostra desta cor, sem mudar nada; uma cor fora das seis aparece na 7ª.</summary>
    private void ShowColor(Color color)
    {
        var syncing = _syncingBar;
        _syncingBar = true;
        try
        {
            var index = Array.IndexOf(EditorPalette.Swatches, color);
            if (index >= 0)
            {
                ((RadioButton)Swatches.Children[index]).IsChecked = true;
            }
            else
            {
                CustomColor = color;
                _customSwatch!.Background = new SolidColorBrush(color);
                _customSwatch.IsChecked = true;
            }
        }
        finally
        {
            _syncingBar = syncing;
        }
    }

    /// <summary>
    /// Ctrl+Shift+E: as anotações viram parte da imagem, com a tela que cresceu em volta (como o "Flatten" do Shottr
    /// 1.10). Depois dá para esconder ou recortar por cima delas; Ctrl+Z volta a ter as anotações.
    /// </summary>
    internal void Flatten()
    {
        CommitText();
        _canvas.CancelGesture();
        _canvas.Select(null);
        var count = _document.Annotations.Count;
        if (!_document.Flatten())
        {
            ShowStatus("Não há anotações para achatar");
            return;
        }
        ShowStatus($"{(count == 1 ? "1 anotação achatada" : $"{count} anotações achatadas")} na imagem: {_document.Pixels.Width} × {_document.Pixels.Height} px (Ctrl+Z desfaz)");
    }

    /// <summary>Tab: a cor da imagem sob o mouse vira a 7ª cor (e vale para a anotação selecionada).</summary>
    internal void PickColorUnderMouse() => PickColorAt(_canvas.ToImage(Mouse.GetPosition(_canvas)));

    internal void PickColorAt(Point imagePoint)
    {
        var crop = _document.Crop;
        if (!new Rect(crop.X, crop.Y, crop.Width, crop.Height).Contains(imagePoint) || _document.Pixels.ColorAt(imagePoint) is not { } color)
        {
            ShowStatus("Ponha o mouse sobre a imagem para pegar a cor dela (Tab)");
            return;
        }
        SetCustomColor(color);
        ShowHint($"Cor {Hex(color)} escolhida: ela fica na 7ª amostra da barra", seconds: 1.8);
    }

    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>
    /// Shift+Tab: copia o código da cor da imagem sob o mouse (#RRGGBB), como o Tab do Shottr e o conta-gotas da seleção
    /// (Ctrl+Shift+5), sem mudar a cor da barra (para isso, o Tab).
    /// </summary>
    internal void CopyColorUnderMouse() => CopyColorAt(_canvas.ToImage(Mouse.GetPosition(_canvas)));

    internal void CopyColorAt(Point imagePoint)
    {
        var crop = _document.Crop;
        if (!new Rect(crop.X, crop.Y, crop.Width, crop.Height).Contains(imagePoint) || _document.Pixels.ColorAt(imagePoint) is not { } color)
        {
            ShowStatus("Ponha o mouse sobre a imagem para copiar a cor dela (Shift+Tab)");
            return;
        }
        var hex = Hex(color);
        try
        {
            SetClipboardText(hex);
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            Log.Error("Falha ao copiar a cor no editor", ex);
            ShowHint("Não deu para copiar a cor: a área de transferência está ocupada por outro programa. Tente de novo.");
            return;
        }
        ShowStatus($"Cor {hex} copiada");
        ShowHint($"Cor {hex} copiada (Tab escolhe a cor para desenhar)", seconds: 1.8);
    }

    // Painel "mais cores" da 7ª amostra

    private System.Windows.Controls.Primitives.Popup? _colorPanel;
    private DateTime _colorPanelClosedAt;
    private TextBox? _hexBox;

    internal void OpenColorPanel()
    {
        // O clique na amostra com o painel aberto já fechou o painel: não reabre.
        if (DateTime.UtcNow - _colorPanelClosedAt < TimeSpan.FromMilliseconds(250))
            return;
        _colorPanel ??= BuildColorPanel();
        _hexBox!.Text = Hex(CustomColor ?? _canvas.Color);
        _hexBox.Tag = null;
        _colorPanel.IsOpen = true;
    }

    /// <summary>O campo do código da cor, para os testes.</summary>
    internal TextBox HexBox => _hexBox!;

    /// <summary>"Usar" ou Enter no código da cor. Código que não existe: o campo fica vermelho até a próxima letra.</summary>
    internal void UseTypedColor()
    {
        if (ParseHex(_hexBox!.Text) is { } color)
        {
            _colorPanel!.IsOpen = false;
            SetCustomColor(color);
        }
        else
        {
            _hexBox.Tag = Ui.Theme.FieldError;
        }
    }

    internal bool ColorPanelOpen => _colorPanel?.IsOpen == true;

    /// <summary>O conteúdo do painel, para os testes desenharem sem abrir o popup (que iria para a tela).</summary>
    internal FrameworkElement ColorPanelContent
    {
        get
        {
            _colorPanel ??= BuildColorPanel();
            return (FrameworkElement)_colorPanel.Child;
        }
    }

    private System.Windows.Controls.Primitives.Popup BuildColorPanel()
    {
        var content = new StackPanel { Margin = new Thickness(12, 10, 12, 12), Width = 6 * 32 };
        content.Children.Add(new TextBlock { Text = "Mais cores", Foreground = DimBrush, FontSize = 11.5, Margin = new Thickness(2, 0, 0, 6) });
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = _customSwatch,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade,
        };
        var chips = new WrapPanel();
        foreach (var color in EditorPalette.More)
        {
            var chip = new Button
            {
                Style = (Style)FindResource("BarButton"),
                ToolTip = Hex(color),
                Content = new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(color), Stroke = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)) },
            };
            chip.Click += (_, _) =>
            {
                popup.IsOpen = false;
                SetCustomColor(color);
            };
            chips.Children.Add(chip);
        }
        content.Children.Add(chips);

        var pick = new Button { Style = (Style)FindResource("ActionButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 6, 0, 0) };
        pick.Content = new TextBlock { Text = "Pegar da imagem (Tab)", Foreground = LinkBrush };
        pick.Click += (_, _) =>
        {
            popup.IsOpen = false;
            StartColorPick();
        };
        content.Children.Add(pick);

        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var use = new Button { Style = (Style)FindResource("ActionButton"), Content = "Usar", Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(use, Dock.Right);
        row.Children.Add(use);
        _hexBox = new TextBox
        {
            Style = Ui.Theme.Field,
            Padding = new Thickness(6, 4, 6, 4),
            FontFamily = new FontFamily("Consolas"),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Código da cor: #RRGGBB (ou #RGB)",
        };
        row.Children.Add(_hexBox);
        content.Children.Add(row);
        _hexBox.TextChanged += (_, _) => _hexBox.Tag = null;
        use.Click += (_, _) => UseTypedColor();
        _hexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                UseTypedColor();
            }
        };

        var panel = new Border
        {
            Background = Ui.Theme.Floating,
            BorderBrush = Ui.Theme.LineStrong,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 4, 14, 14),
            Child = content,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.5 },
        };
        // O painel abre numa janela à parte: fonte e cor não vêm do editor sozinhas.
        System.Windows.Documents.TextElement.SetFontFamily(panel, FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(panel, FontSize);
        System.Windows.Documents.TextElement.SetForeground(panel, Brushes.White);
        Ui.Theme.Use(panel);
        popup.Child = panel;
        popup.Closed += (_, _) =>
        {
            _colorPanelClosedAt = DateTime.UtcNow;
            ShowColor(_canvas.Color); // fechou sem escolher: a barra volta a marcar a cor em uso
        };
        return popup;
    }

    /// <summary>"#1E88E5", "1e88e5" ou "#18E" (abreviado); null se não é uma cor.</summary>
    internal static Color? ParseHex(string text)
    {
        var hex = text.Trim().TrimStart('#');
        if (hex.Length == 3)
            hex = string.Concat(hex.Select(c => $"{c}{c}"));
        return hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : null;
    }

    /// <summary>Conta-gotas pelo painel: o próximo clique na imagem escolhe a cor.</summary>
    private void StartColorPick()
    {
        CommitText();
        ShowHint("Clique na cor que quer usar  ·  Esc desiste", seconds: 0);
        _canvas.PickPoint(point =>
        {
            HideHint();
            if (point is { } picked)
                PickColorAt(picked);
            else
                ShowColor(_canvas.Color);
        });
    }

    /// <summary>Aplica uma mudança da barra (cor, tamanho, estilo) à anotação selecionada, se houver.</summary>
    private void ChangeSelected(Func<Annotation, Annotation> change)
    {
        if (_canvas.Selection.Count > 0)
            _document.ReplaceMany(_canvas.Selection, change);
    }

    /// <summary>Ao selecionar uma anotação, a barra passa a mostrar a cor, o tamanho e as opções dela (sem mudar nada).</summary>
    private void SyncBarToSelection()
    {
        var selected = _canvas.SelectedAnnotations;
        if (selected.Count == 0)
            return;
        _syncingBar = true;
        try
        {
            // Com várias, o que elas têm em comum (cor, tamanho); as opções de um tipo, só se forem todas dele.
            if (AnnotationStyle.Common(selected, AnnotationStyle.ColorOf) is { } found)
                ShowColor(found);
            if (AnnotationStyle.Common(selected, AnnotationStyle.LevelOf) is int size)
                SetSize(size);
            if (selected[0] is TextAnnotation text && selected.All(a => a is TextAnnotation))
            {
                ShowTextStyle(text);
                if (selected.Any(a => Math.Abs(((TextAnnotation)a).FontSize - text.FontSize) > 0.05))
                    _textBar.ShowSize(null); // tamanhos diferentes: o campo fica vazio
            }
            var annotation = selected[0];
            if (selected.Any(a => a.GetType() != annotation.GetType()))
                return;
            switch (annotation)
            {
                case ArrowAnnotation arrow:
                    _canvas.ArrowEnds = arrow.BothEnds ? ArrowEnds.Both : ArrowEnds.One;
                    SyncOption(_arrowOptions, _canvas.ArrowEnds);
                    break;
                case LineAnnotation:
                    _canvas.ArrowEnds = ArrowEnds.Line;
                    SyncOption(_arrowOptions, ArrowEnds.Line);
                    break;
                case RectangleAnnotation or EllipseAnnotation:
                    _canvas.Fill = annotation is RectangleAnnotation r ? r.Fill : ((EllipseAnnotation)annotation).Fill;
                    SyncOption(_fillOptions, _canvas.Fill);
                    break;
                case PointerAnnotation { Captured: false } pointer:
                    _canvas.PointerLook = pointer.Look;
                    SyncOption(_pointerOptions, pointer.Look);
                    break;
                case RedactAnnotation or PixelateAnnotation or BlurAnnotation:
                    _canvas.HideMode = ModeOf(annotation);
                    if (annotation is not RedactAnnotation)
                        _canvas.TextOnly = annotation is PixelateAnnotation p ? p.TextOnly : ((BlurAnnotation)annotation).TextOnly;
                    SyncHideOptions();
                    break;
            }
        }
        finally
        {
            _syncingBar = false;
        }
    }


    private void BuildSizes()
    {
        string[] names = ["Fino", "Médio", "Grosso"];
        double[] dots = [5, 8, 12];
        for (var i = 0; i < names.Length; i++)
        {
            var level = i;
            var button = new RadioButton
            {
                GroupName = "Size",
                Style = (Style)FindResource("ToolButton"),
                ToolTip = $"{names[i]} (teclas - e +)",
                IsChecked = i == 1,
                Content = new System.Windows.Shapes.Ellipse { Width = dots[i], Height = dots[i], Fill = Brushes.White },
            };
            button.Checked += (_, _) =>
            {
                _canvas.SizeLevel = level;
                if (_syncingBar)
                    return;
                _textBar.ShowSize(EditorPalette.TextSize[level]);
                if (_typing is { } typing)
                {
                    typing.Size = EditorPalette.TextSize[level];
                    typing.Restyle();
                }
                else if (_canvas.SelectedAnnotation is SpotlightAnnotation || (_canvas.SelectedAnnotation is null && _canvas.Tool == EditorTool.Spotlight))
                {
                    // Os holofotes escurecem juntos: o quanto escurece vale para todos.
                    _document.Update(a => a is SpotlightAnnotation s ? s with { Level = level } : a);
                }
                else
                {
                    ChangeSelected(a => a.WithSize(level));
                }
            };
            Sizes.Children.Add(button);
        }
    }

    // Teclado e zoom

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_textBar.Owns(e.OriginalSource))
            return; // o campo do tamanho da letra cuida das teclas (números, Enter, Esc, setas)
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // A faixa de quadros e o tempo do quadro têm teclas próprias (setas, Delete, digitar o tempo).
        if (FramesKey(e.OriginalSource, key, Keyboard.Modifiers) is { } handled)
        {
            e.Handled = handled;
            return;
        }
        e.Handled = HandleKeyPress(key, Keyboard.Modifiers);
    }

    private void UseToolKey(string id)
    {
        if (id is "arrow" or "line")
        {
            // Seta e linha são a mesma ferramenta: a linha é a seta sem ponta; a tecla da seta volta a ter ponta.
            // Como as outras teclas, tira a seleção antes (senão a seta recém-desenhada viraria linha).
            _canvas.Select(null);
            SetTool(EditorTool.Arrow);
            if (id == "line")
                SetArrowEnds(ArrowEnds.Line);
            else if (_canvas.ArrowEnds == ArrowEnds.Line)
                SetArrowEnds(ArrowEnds.One);
            return;
        }
        SetTool(EditorShortcuts.Tools.First(t => t.Id == id).Tool);
    }

    /// <summary>Atalhos do editor; retorna false para teclas que ele não usa.</summary>
    internal bool HandleKeyPress(Key key, ModifierKeys modifiers)
    {
        if (_typing is not null)
            return false; // digitando: as teclas são do texto
        if (modifiers.HasFlag(ModifierKeys.Control))
            return HandleControlKey(key, modifiers.HasFlag(ModifierKeys.Shift));
        // O "+" do teclado americano e do ABNT2 é Shift + a tecla do "=": vale como o + do teclado numérico.
        if (modifiers == ModifierKeys.Shift && key == Key.OemPlus)
            return HandleKey(key);
        if (modifiers == ModifierKeys.Shift && key == Key.Tab)
        {
            CopyColorUnderMouse();
            return true;
        }
        if (modifiers == ModifierKeys.Shift && Nudge(key, 10))
            return true;
        return modifiers == ModifierKeys.None && HandleKey(key);
    }

    private bool HandleControlKey(Key key, bool shift)
    {
        if (shift && key is Key.OemPeriod or Key.OemComma && TextSizeKeys)
            return _textBar.HandleKey(key, ModifierKeys.Control | ModifierKeys.Shift);
        switch (key)
        {
            case Key.Z when shift:
            case Key.Y:
                _document.Redo();
                return true;
            case Key.Z:
                _document.Undo();
                return true;
            case Key.C when shift:
                CopyText();
                return true;
            case Key.T when shift:
                CopyText(table: true);
                return true;
            case Key.C:
                Copy();
                return true;
            case Key.D:
                DuplicateSelected();
                return true;
            case Key.A when !shift:
                SelectAllAnnotations();
                return true;
            case Key.B when !shift:
                OpenOnBoard();
                return true;
            case Key.M when !shift:
                ToggleCapturedPointer();
                return true;
            case Key.S when shift:
                SaveAs();
                return true;
            case Key.S:
                Save();
                return true;
            case Key.W:
                Close();
                return true;
            case Key.P:
                PrintImage();
                return true;
            case Key.O:
                OpenDialog();
                return true;
            case Key.V:
                Paste();
                return true;
            case Key.R:
                Rotate(clockwise: !shift);
                return true;
            case Key.E when shift:
                Flatten();
                return true;
            case Key.E:
                AskAdjust();
                return true;
            case Key.D0 or Key.NumPad0:
                FitToWindow(maxZoom: 4);
                return true;
            case Key.D1 or Key.NumPad1:
                SetZoom(1);
                return true;
            case Key.D2 or Key.NumPad2 when !shift:
                ZoomToSelection();
                return true;
            case Key.OemPlus or Key.Add:
                ZoomCentered(1.25);
                return true;
            case Key.OemMinus or Key.Subtract:
                ZoomCentered(1 / 1.25);
                return true;
            default:
                return false;
        }
    }

    private bool HandleKey(Key key)
    {
        // As teclas das ferramentas vêm antes das fixas: um número que é de ferramenta não escolhe a cor.
        if (EditorShortcuts.Name(key) is { } name && _toolMap.TryGetValue(name, out var id))
        {
            UseToolKey(id);
            return true;
        }
        switch (key)
        {
            case >= Key.D1 and <= Key.D6:
                SetColor(key - Key.D1);
                return true;
            case >= Key.NumPad1 and <= Key.NumPad6:
                SetColor(key - Key.NumPad1);
                return true;
            case Key.D7 or Key.NumPad7:
                if (CustomColor is null)
                    OpenColorPanel();
                else
                    _customSwatch!.IsChecked = true;
                return true;
            case Key.Tab:
                PickColorUnderMouse();
                return true;
            case Key.Enter when _canvas.Area is { } area:
                CropToArea(area);
                return true;
            case Key.OemMinus or Key.Subtract when TextSizeKeys:
                _textBar.StepSize(-1);
                return true;
            case Key.OemPlus or Key.Add when TextSizeKeys:
                _textBar.StepSize(1);
                return true;
            case Key.OemMinus or Key.Subtract:
                SetSize(_canvas.SizeLevel - 1);
                return true;
            case Key.OemPlus or Key.Add:
                SetSize(_canvas.SizeLevel + 1);
                return true;
            case Key.F:
                SetFrame(_document.Frame is null ? _lastFrame : null);
                return true;
            case Key.K when _document.IsAnimated:
                TogglePlay();
                return true;
            case Key.OemComma when _document.IsAnimated:
                StepFrame(-1);
                return true;
            case Key.OemPeriod when _document.IsAnimated:
                StepFrame(1);
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when Nudge(key, 1):
                return true;
            case Key.OemCloseBrackets:
                _canvas.ReorderSelected(front: true);
                return true;
            case Key.OemOpenBrackets:
                _canvas.ReorderSelected(front: false);
                return true;
            case Key.Left or Key.PageUp:
                Navigate(-1);
                return true;
            case Key.Right or Key.PageDown:
                Navigate(1);
                return true;
            case Key.Home:
                Navigate(int.MinValue);
                return true;
            case Key.End:
                Navigate(int.MaxValue);
                return true;
            case Key.F11:
                ToggleFullScreen();
                return true;
            case Key.I:
                ToggleInfo();
                return true;
            case Key.Space:
                HoldSpace();
                return true;
            case Key.Delete when _canvas.Selection.Count == 0:
                DeleteCurrentFile(confirm: true);
                return true;
            case Key.Delete or Key.Back:
                _canvas.DeleteSelected();
                return true;
            case Key.Escape:
                // O painel da moldura e o das cores não pegam o foco: o Esc chegava aqui e fechava o editor.
                if (_framePanel is { IsOpen: true } || _colorPanel is { IsOpen: true })
                {
                    _framePanel?.IsOpen = false;
                    _colorPanel?.IsOpen = false;
                }
                else if (_canvas.IsPicking)
                    _canvas.CancelPick();
                else if (_canvas.IsBusy || _canvas.IsMeasuring)
                    _canvas.CancelGesture();
                else if (_canvas.Area is not null)
                    _canvas.ClearArea();
                else if (_canvas.Selection.Count > 0)
                    _canvas.Select(null);
                else if (_beforeFullScreen is not null)
                    ToggleFullScreen();
                else
                    Close();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Setas com anotações selecionadas: andam <paramref name="pixels"/> pixels da imagem (Shift, 10), como no quadro.
    /// Sem seleção, ← e → continuam passando de imagem.
    /// </summary>
    private bool Nudge(Key key, double pixels)
    {
        if (_canvas.Selection.Count == 0 || key is not (Key.Left or Key.Right or Key.Up or Key.Down))
            return false;
        _canvas.NudgeSelected(key switch
        {
            Key.Left => new Vector(-pixels, 0),
            Key.Right => new Vector(pixels, 0),
            Key.Up => new Vector(0, -pixels),
            _ => new Vector(0, pixels),
        });
        return true;
    }

    /// <summary>O quadro que recebe o "Abrir no quadro" (o aberto, ou o último); os testes trocam por um fora da tela.</summary>
    internal static Func<Board.BoardWindow> BoardToOpen = () => Board.BoardWindow.Open();

    /// <summary>
    /// Leva a imagem (a parte recortada) e as anotações para o quadro: a imagem vira um item e as anotações ficam
    /// soltas por cima, editáveis. As que só existem no editor (esconder, lupa) viram a imagem do que mostram, e o
    /// holofote fica de fora, como no copiar e colar.
    /// </summary>
    internal void OpenOnBoard()
    {
        CommitText();
        // Num GIF animado, o quadro mostrado, com as anotações dele.
        var items = AnnotationClipboard.ForBoardWithImage(_document.FramePixels(_frame), _document.Crop,
            [.. _document.Annotations.Where(a => !_document.IsAnimated || a.ShowsOn(_frame))]);
        BoardToOpen().AddGroup(items);
        ShowStatus(items.Count == 1 ? "Imagem levada para o quadro" : $"Imagem e {items.Count - 1} anotações levadas para o quadro");
    }

    /// <summary>Ctrl+A: todas as anotações, com a ferramenta de seleção (para mover, recolorir ou apagar juntas).</summary>
    internal void SelectAllAnnotations()
    {
        CommitText();
        if (_document.Annotations.Count == 0)
        {
            ShowStatus("Não há anotações para selecionar");
            return;
        }
        SetTool(EditorTool.Select);
        _canvas.SelectAll();
        ShowStatus($"{_document.Annotations.Count} anotações selecionadas");
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            return;
        e.Handled = true;
        ZoomAround(e.GetPosition(_canvas), e.Delta > 0 ? 1.25 : 1 / 1.25);
    }

    private void ZoomCentered(double factor) =>
        ZoomAround(Scroller.TranslatePoint(new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2), _canvas), factor);

    /// <summary>Muda o zoom mantendo parado o ponto da imagem que está sob <paramref name="anchor"/>.</summary>
    private void ZoomAround(Point anchor, double factor)
    {
        CommitText();
        _fitMaxZoom = null;
        var image = _canvas.ToImage(anchor);
        var before = _canvas.TranslatePoint(anchor, Scroller);
        _canvas.Zoom *= factor;
        Scroller.UpdateLayout();
        var after = _canvas.TranslatePoint(_canvas.FromImage(image), Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + after.X - before.X);
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + after.Y - before.Y);
    }

    /// <summary>
    /// Ctrl+2 (do Shottr): amplia até o trecho marcado, ou as anotações selecionadas, encherem a janela (com folga, até
    /// 800%) e os põe no meio. Sem nenhum dos dois, avisa.
    /// </summary>
    internal void ZoomToSelection()
    {
        Rect target;
        if (_canvas.Area is { } area)
            target = area;
        else if (_canvas.SelectedAnnotations is { Count: > 0 } chosen)
            target = AnnotationList.BoundsOf(chosen);
        else
        {
            ShowHint("Marque um trecho ou selecione anotações para ampliar nelas (Ctrl+2). Ctrl+0 ajusta a imagem à janela.");
            return;
        }
        if (target.IsEmpty)
            return;
        CommitText();
        _fitMaxZoom = null;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var width = Math.Max(1, Scroller.ViewportWidth * 0.85);
        var height = Math.Max(1, Scroller.ViewportHeight * 0.85);
        _canvas.Zoom = Math.Min(8, Math.Min(width / (Math.Max(1, target.Width) / scale), height / (Math.Max(1, target.Height) / scale)));
        Scroller.UpdateLayout();
        var center = _canvas.TranslatePoint(_canvas.FromImage(new Point(target.X + target.Width / 2, target.Y + target.Height / 2)), Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + center.X - Scroller.ViewportWidth / 2);
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + center.Y - Scroller.ViewportHeight / 2);
    }

    private void SetZoom(double zoom)
    {
        CommitText();
        _fitMaxZoom = null;
        _canvas.Zoom = zoom;
    }

    /// <summary>Ajusta a imagem à janela e continua ajustando quando a janela ou a imagem mudam de tamanho.</summary>
    private void FitToWindow(double maxZoom)
    {
        CommitText();
        _fitMaxZoom = maxZoom;
        _shownSize = _document.OutputSize;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var width = Math.Max(1, Scroller.ViewportWidth - Stage.Margin.Left - Stage.Margin.Right);
        var height = Math.Max(1, Scroller.ViewportHeight - Stage.Margin.Top - Stage.Margin.Bottom);
        var output = _document.OutputSize;
        _canvas.Zoom = Math.Min(maxZoom, Math.Min(width / (output.Width / scale), height / (output.Height / scale)));
    }

    private void Refit()
    {
        if (_fitMaxZoom is { } max && IsLoaded)
            FitToWindow(max);
    }

    private void OnDocumentChanged()
    {
        RefreshFrames();
        UpdateStatus();
        UpdateInfo();
        UpdateToolOptions(); // o próximo número do contador muda a cada contador posto
        UpdatePointerButton();
        // A tela cresceu (ou diminuiu) para a esquerda ou para cima: com zoom livre, a vista acompanha, para a
        // imagem não pular de lugar.
        var origin = CanvasOrigin();
        if (origin != _shownOrigin)
        {
            var (dx, dy) = (_shownOrigin.X - origin.X, _shownOrigin.Y - origin.Y);
            _shownOrigin = origin;
            if (_fitMaxZoom is null && IsLoaded)
            {
                Scroller.UpdateLayout();
                Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + dx * _canvas.DipsPerPixel);
                Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + dy * _canvas.DipsPerPixel);
            }
        }
        // Girar, redimensionar ou desfazer muda o tamanho: ajustando à janela, reajusta.
        if (_document.OutputSize != _shownSize)
            Refit();
    }

    private (int X, int Y) _shownOrigin; // o canto do canvas, em pixels da imagem

    private (int X, int Y) CanvasOrigin()
    {
        var extent = _document.Extent;
        var (x, y) = _document.FrameInset;
        return (extent.X - x, extent.Y - y);
    }

    /// <summary>Clique no fundo escuro em volta da imagem: as ferramentas de desenho começam ali (a tela cresce até o desenho).</summary>
    private void OnOutsideDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || _panFrom is not null || !_canvas.DrawsOutside || OverTextBox)
            return;
        var at = e.GetPosition(Scroller);
        if (at.X >= Scroller.ViewportWidth || at.Y >= Scroller.ViewportHeight)
            return; // barras de rolagem
        CommitText();
        e.Handled = _canvas.PointerDownOutside(e);
    }

    // Mover a vista: botão do meio, Espaço + arrasto, ou arrasto fora das anotações com a seleção

    private void HoldSpace()
    {
        if (_spaceDown)
            return;
        _spaceDown = true;
        Mouse.OverrideCursor = Cursors.Hand;
    }

    private void ReleaseSpace()
    {
        if (!_spaceDown)
            return;
        _spaceDown = false;
        if (_panFrom is null)
            Mouse.OverrideCursor = null;
    }

    private void OnPanStart(object sender, MouseButtonEventArgs e)
    {
        if (_panFrom is not null || _canvas.IsBusy)
            return;
        var at = e.GetPosition(Scroller);
        if (at.X >= Scroller.ViewportWidth || at.Y >= Scroller.ViewportHeight || OverTextBox)
            return; // barras de rolagem e a caixa de texto ficam com o clique
        var left = e.ChangedButton == MouseButton.Left;
        // Com a seleção, arrastar no vazio move a vista quando há o que rolar; com a imagem toda à
        // vista (ou com Shift), o arrasto chega ao canvas e marca um trecho. Ctrl+clique marca a área de uma cor.
        var canScroll = Scroller.ScrollableWidth > 0.5 || Scroller.ScrollableHeight > 0.5;
        var emptySpot = left && _canvas.Tool == EditorTool.Select && e.ClickCount == 1 && canScroll
            && (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) == 0
            && !_canvas.HasAnnotationAt(_canvas.ToImage(e.GetPosition(_canvas)));
        if (e.ChangedButton != MouseButton.Middle && !(left && _spaceDown) && !emptySpot)
            return;
        e.Handled = true;
        CommitText();
        _canvas.Focus();
        if (emptySpot)
            _canvas.Select(null);
        _panFrom = at;
        _panOffset = new Vector(Scroller.HorizontalOffset, Scroller.VerticalOffset);
        Scroller.CaptureMouse();
        Mouse.OverrideCursor = Cursors.ScrollAll;
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (_panFrom is not { } from)
            return;
        e.Handled = true;
        var delta = e.GetPosition(Scroller) - from;
        Scroller.ScrollToHorizontalOffset(_panOffset.X - delta.X);
        Scroller.ScrollToVerticalOffset(_panOffset.Y - delta.Y);
    }

    private void EndPan()
    {
        if (_panFrom is null)
            return;
        _panFrom = null;
        if (Scroller.IsMouseCaptured)
            Scroller.ReleaseMouseCapture();
        Mouse.OverrideCursor = _spaceDown ? Cursors.Hand : null;
    }

    private void OnMouseSideButtons(object sender, MouseButtonEventArgs e)
    {
        // Botões laterais do mouse (voltar/avançar) trocam de imagem.
        if (e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2))
            return;
        e.Handled = true;
        Navigate(e.ChangedButton == MouseButton.XButton1 ? -1 : 1);
    }

    private void ToggleFullScreen()
    {
        CommitText();
        if (_beforeFullScreen is { } before)
        {
            _beforeFullScreen = null;
            // Normal antes de pôr a borda de volta (o inverso do cuidado na entrada): trocar o estilo com ela ainda
            // maximizada não muda o tamanho, e a janela que estava maximizada voltava cobrindo a barra de tarefas.
            WindowState = WindowState.Normal;
            WindowStyle = before.Style;
            ResizeMode = before.Resize;
            WindowState = before.State;
            TopBar.Visibility = OptionsBar.Visibility = BottomBar.Visibility = Visibility.Visible;
            InfoPanel.Visibility = _infoOpen ? Visibility.Visible : Visibility.Collapsed;
            Stage.Margin = new Thickness(24);
        }
        else
        {
            _beforeFullScreen = (WindowState, WindowStyle, ResizeMode);
            TopBar.Visibility = OptionsBar.Visibility = BottomBar.Visibility = InfoPanel.Visibility = Visibility.Collapsed;
            Stage.Margin = new Thickness(0);
            // Normal antes de tirar a borda: maximizada já sem borda, a janela cobre a barra de tarefas.
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
    }

    // Pasta: ← e → percorrem as imagens da pasta do arquivo aberto

    private string[] FolderFiles(string path, bool refresh = false)
    {
        var dir = Path.GetDirectoryName(path);
        if (refresh || _folder is null || !string.Equals(dir, _folderDir, StringComparison.OrdinalIgnoreCase))
        {
            _folder = ImageFiles.Siblings(path);
            _folderDir = dir;
        }
        return _folder;
    }

    /// <summary>As imagens da pasta e a posição de <paramref name="path"/> nela (-1 se não está).</summary>
    private (string[] Files, int Index) Locate(string path)
    {
        var files = FolderFiles(path);
        var index = Array.FindIndex(files, f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        // Arquivo novo (captura salva agora, imagem copiada para a pasta): relê a pasta, uma vez por arquivo.
        if (index < 0 && !string.Equals(_folderRefreshedFor, path, StringComparison.OrdinalIgnoreCase))
        {
            _folderRefreshedFor = path;
            files = FolderFiles(path, refresh: true);
            index = Array.FindIndex(files, f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        }
        return (files, index);
    }

    /// <summary>Vai para outra imagem da pasta: -1 anterior, 1 próxima, int.MinValue a primeira, int.MaxValue a última.</summary>
    internal void Navigate(int step)
    {
        var anchor = _failedPath is not null && Math.Sign(step) == _failedDirection ? _failedPath : null;
        if ((_pendingPath ?? anchor ?? _document.Path) is not { } from || _canvas.IsBusy)
            return;
        CommitText();
        var (files, index) = Locate(from);
        if (files.Length == 0)
            return;
        int Target() => step switch
        {
            int.MinValue => 0,
            int.MaxValue => files.Length - 1,
            _ => index + step,
        };
        var target = Target();
        if (target < 0 || target >= files.Length || step == int.MaxValue)
        {
            // Nas pontas, relê a pasta: as capturas tiradas com o editor aberto entram no fim dela.
            files = FolderFiles(from, refresh: true);
            index = Array.FindIndex(files, f => string.Equals(f, from, StringComparison.OrdinalIgnoreCase));
            target = Target();
        }
        if (files.Length == 0 || target < 0 || target >= files.Length)
        {
            ShowStatus(target < 0 ? "Esta é a primeira imagem da pasta" : "Esta é a última imagem da pasta");
            return;
        }
        if (target != index && !ShowIfOpen(files[target], except: this) && ConfirmLeave())
            LoadFile(files[target], Math.Sign(target - index));
    }

    /// <summary>Abre outro arquivo nesta janela, decodificando fora da thread da interface.</summary>
    internal void LoadFile(string path, int direction = 0)
    {
        var ticket = ++_loadTicket;
        var version = _document.Version;
        _pendingPath = path;
        Request(path).ContinueWith(task => Dispatcher.BeginInvoke(() => Arrive(task, path, ticket, version, direction)), TaskScheduler.Default);
    }

    /// <summary>A imagem pedida pelo <see cref="LoadFile"/> chegou (ou falhou).</summary>
    private void Arrive(Task<LoadedImage> task, string path, int ticket, int version, int direction)
    {
        if (ticket != _loadTicket || _closed)
            return; // já pediram outra imagem
        // Com uma pergunta aberta (salvar, substituir, redimensionar, ajustes), uma caixa de texto ou um arrasto,
        // trocar de imagem agora faria o código de depois gravar os pixels de uma no arquivo da outra (ou jogaria
        // fora o texto sendo digitado). Espera terminar; se a pessoa editou nesse meio-tempo, a troca desiste abaixo.
        if (ComponentDispatcher.IsThreadModal || _typing is not null || _canvas.IsBusy)
        {
            var later = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(200) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                Arrive(task, path, ticket, version, direction);
            };
            later.Start();
            return;
        }
        _pendingPath = null;
        if (_document.Version != version)
        {
            // A pessoa anotou nesta imagem enquanto a outra carregava: trocar agora apagaria isso.
            ShowHint($"{Path.GetFileName(path)} não abriu porque esta imagem foi editada enquanto ela carregava.");
            return;
        }
        if (task.Exception is { } error)
        {
            var reason = error.InnerException ?? error;
            Log.Error($"Não consegui abrir {path}", reason);
            ShowStatus($"Não deu para abrir {Path.GetFileName(path)}: {reason.Message}");
            (_failedPath, _failedDirection) = direction != 0 ? (path, direction) : (null, 0);
            return;
        }
        _failedPath = null;
        Show(task.Result);
        if (direction != 0)
            Prefetch(direction);
    }

    private Task<LoadedImage> Request(string path)
    {
        if (_prefetch is { } ready && string.Equals(ready.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            _prefetch = null;
            return ready.Task;
        }
        return Task.Run(() => ImageFiles.Load(path));
    }

    /// <summary>Decodifica de antemão a imagem seguinte no sentido em que a pessoa está indo.</summary>
    private void Prefetch(int direction)
    {
        if (_document.Path is not { } current)
            return;
        var (files, index) = Locate(current);
        var next = index + direction;
        if (index < 0 || next < 0 || next >= files.Length)
            return;
        var path = files[next];
        var task = Task.Run(() => ImageFiles.Load(path));
        task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // o erro só importa se a pessoa chegar lá
        _prefetch = (path, task);
    }

    private void Show(LoadedImage image)
    {
        EndText(commit: false);
        _canvas.CancelGesture();
        _canvas.Select(null);
        Pause();
        RememberEdits(); // da imagem que sai
        _document.Load(image.Pixels, image.Path, image.Metadata, image.Animation);
        _pages = image.Pages;
        _savedVersion = _cleanVersion = _document.Version;
        var restored = RestoreEdits(allowed: image.Animation is null && image.Pages == 1);
        OfferPointer(null, inFile: false);
        _openedVersion = _document.Version;
        UpdatePointerButton();
        _overwriteConfirmed = false;
        _fileOrientation = JpegOrientation(image.Path, image.Metadata);
        _statusTimer.Stop(); // a mensagem era sobre a imagem anterior
        UpdateTitle();
        FitToWindow(maxZoom: 1);
        StartFrames();
        UpdateStatus();
        UpdateInfo();
        if (restored)
            ShowRestoredHint();
    }

    private void OpenDialog()
    {
        CommitText();
        var dialog = new OpenFileDialog
        {
            Title = "Abrir imagem",
            Filter = ImageFiles.OpenFilter,
            InitialDirectory = _document.Path is { } path ? Path.GetDirectoryName(path) : SaveFolder,
        };
        if (dialog.ShowDialog(this) == true && !ShowIfOpen(dialog.FileName, except: this) && ConfirmLeave())
            LoadFile(dialog.FileName);
    }

    private static string[] DroppedImages(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
            ? [.. files.Where(f => ImageFiles.IsImage(f) && File.Exists(f))]
            : [];

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedImages(e.Data).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var files = DroppedImages(e.Data);
        if (files.Length == 0)
            return;
        e.Handled = true;
        // Depois do soltar: uma pergunta durante o arraste deixaria o Explorer travado esperando.
        Dispatcher.BeginInvoke(() => OpenDropped(files));
    }

    /// <summary>Imagens soltas na janela: uma abre aqui; de várias, pergunta se vão todas para o lote ou só a primeira.</summary>
    internal void OpenDropped(string[] files)
    {
        if (files.Length > 1)
        {
            var answer = AskManyDropped(this, files.Length);
            if (answer == MessageBoxResult.Yes)
                SendToBatch(files);
            if (answer != MessageBoxResult.No)
                return;
        }
        if (string.Equals(Path.GetFullPath(files[0]), _document.Path, StringComparison.OrdinalIgnoreCase))
            return; // já é a imagem desta janela
        if (!ShowIfOpen(files[0], except: this) && ConfirmLeave())
            LoadFile(files[0]);
    }

    /// <summary>A pergunta de várias imagens soltas (Sim = todas no lote, Não = só a primeira); os testes trocam.</summary>
    internal static Func<Window, int, MessageBoxResult> AskManyDropped { get; set; } = (owner, count) => DarkMessage.Ask(owner,
        $"Você soltou {count} imagens", "O editor abre uma de cada vez.", null, MessageBoxResult.Cancel,
        ("Converter ou juntar em PDF", MessageBoxResult.Yes), ("Abrir só a primeira", MessageBoxResult.No), ("Cancelar", MessageBoxResult.Cancel));

    /// <summary>A janela de lote com as imagens soltas; os testes trocam.</summary>
    internal static Action<string[]> SendToBatch { get; set; } = files => Batch.BatchWindow.Open(files);

    // Imagem: girar, espelhar, redimensionar, colar, Lixeira

    private void Rotate(bool clockwise)
    {
        CommitText();
        _canvas.CancelGesture();
        _document.Rotate(clockwise);
    }

    private void Flip(bool horizontal)
    {
        CommitText();
        _canvas.CancelGesture();
        _document.Flip(horizontal);
    }

    private void AskResize()
    {
        CommitText();
        var crop = _document.Crop;
        if (ResizeDialog.Ask(this, crop.Width, crop.Height) is not { } size)
            return;
        // Acima disso a memória acaba (cada megapixel ocupa 4 MB, e o editor guarda cópias para desfazer).
        const long MaxPixels = 150_000_000;
        if ((long)size.Width * size.Height > MaxPixels)
        {
            ShowHint($"{size.Width} × {size.Height} é grande demais: o limite é de 150 megapixels.");
            return;
        }
        _document.Resize(size.Width, size.Height);
        ShowStatus($"Redimensionada para {size.Width} × {size.Height} px");
    }

    // Anotação copiada (Ctrl+C com ela selecionada; a imagem inteira também vai para a área de
    // transferência): o Ctrl+V cola uma cópia dela enquanto ninguém copiar outra coisa. Vale entre as janelas.
    private void Paste()
    {
        // As anotações copiadas aqui ou no quadro, enquanto a área de transferência não mudou.
        if (AnnotationClipboard.TakeForEditor(ClipboardVersion()) is { } copied)
        {
            PasteAnnotations(copied.Items, copied.Pastes);
            return;
        }
        if (ImageFiles.FromClipboard() is { } image)
            PasteImage(image);
        else
            ShowStatus("A área de transferência não tem imagem");
    }

    /// <summary>Ctrl+D: uma cópia da anotação selecionada, um pouco para o lado.</summary>
    internal void DuplicateSelected()
    {
        CommitText();
        if (_canvas.SelectedAnnotations is { Count: > 0 } selected)
            PasteAnnotations(selected, 1);
        else
            ShowStatus("Selecione uma anotação para duplicar (Ctrl+D)");
    }

    /// <summary>Põe cópias das anotações <paramref name="steps"/> passos para o lado e para baixo; a última fica selecionada.</summary>
    private void PasteAnnotations(IReadOnlyList<Annotation> annotations, int steps)
    {
        CommitText();
        var offset = 16 / _canvas.DipsPerPixel * steps;
        // Coladas noutra imagem (ou vindas do quadro), fora do que aparece dela: vão para o meio.
        var crop = _document.Crop;
        var copies = AnnotationClipboard.Place(annotations, new Vector(offset, offset), new Rect(crop.X, crop.Y, crop.Width, crop.Height));
        var start = _document.Annotations.Count;
        _document.AddMany(copies);
        if (copies.Count > 1 || (_canvas.Tool != EditorTool.Select && copies.Any(c => c is CounterAnnotation)))
            SetTool(EditorTool.Select); // várias só andam juntas com a seleção; com o contador, o clique numeraria
        _canvas.SelectMany(Enumerable.Range(start, copies.Count)); // as coladas ficam selecionadas, para mover juntas
        ShowStatus(copies.Count == 1 ? "Cópia da anotação: arraste para posicionar" : $"{copies.Count} anotações coladas");
    }

    /// <summary>Põe a imagem por cima, no meio da parte visível; reduz se ela passar de 80% do recorte.</summary>
    internal void PasteImage(BitmapSource image)
    {
        CommitText();
        var crop = _document.Crop;
        var scale = Math.Min(1, Math.Min(crop.Width * 0.8 / image.PixelWidth, crop.Height * 0.8 / image.PixelHeight));
        double width = Math.Max(1, Math.Round(image.PixelWidth * scale)), height = Math.Max(1, Math.Round(image.PixelHeight * scale));
        var center = Scroller.ViewportWidth > 0
            ? _canvas.ToImage(Scroller.TranslatePoint(new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2), _canvas))
            : new Point(crop.X + crop.Width / 2.0, crop.Y + crop.Height / 2.0);
        var x = Math.Clamp(Math.Round(center.X - width / 2), crop.X, Math.Max(crop.X, crop.Right - width));
        var y = Math.Clamp(Math.Round(center.Y - height / 2), crop.Y, Math.Max(crop.Y, crop.Bottom - height));
        _document.Add(new ImageAnnotation(new Rect(x, y, width, height), image));
        SetTool(EditorTool.Select);
        _canvas.Select(_document.Annotations.Count - 1);
        ShowStatus("Imagem colada: arraste para posicionar; Delete apaga");
    }

    /// <summary>Manda o arquivo aberto para a Lixeira e mostra a imagem seguinte da pasta (ou fecha, se era a última).</summary>
    internal void DeleteCurrentFile(bool confirm)
    {
        CommitText();
        if (_document.Path is not { } path || !File.Exists(path) || _pendingPath is not null)
        {
            ShowStatus("A imagem não está salva em nenhum arquivo");
            return;
        }
        if (confirm && DarkMessage.Ask(this, "Mover para a Lixeira?", Path.GetFileName(path), "Dá para recuperar pela Lixeira do Windows.",
                MessageBoxResult.Cancel, destructive: true, ("Mover para a Lixeira", MessageBoxResult.Yes), ("Cancelar", MessageBoxResult.Cancel)) != MessageBoxResult.Yes)
            return;
        var (_, index) = Locate(path);
        try
        {
            Recycle(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Error($"Falha ao mandar {path} para a Lixeira", ex);
            DarkMessage.Tell(this, "Não deu para apagar", ex.Message);
            return;
        }
        Log.Info($"Editor: {path} foi para a Lixeira");
        _cleanVersion = _document.Version; // o arquivo saiu: não há o que salvar
        _cleanState = null; // nem edição para guardar
        EditSessions.Forget(path);
        _prefetch = null;
        var files = FolderFiles(path, refresh: true);
        if (files.Length == 0)
            Close();
        else
            ShowNextAfterDelete(files[Math.Clamp(index, 0, files.Length - 1)]);
    }

    /// <summary>A seguinte à que foi para a Lixeira; se ela já está em outro editor, fica com ele, e este fecha.</summary>
    private void ShowNextAfterDelete(string next)
    {
        if (ShowIfOpen(next, except: this))
            Close();
        else
            LoadFile(next);
    }

    /// <summary>O arquivo aberto, se ele existe no disco; senão avisa na barra e retorna null.</summary>
    private string? CurrentFile()
    {
        if (_document.Path is { } path && File.Exists(path))
            return path;
        ShowStatus("A imagem não está salva em nenhum arquivo");
        return null;
    }

    internal void RevealFile()
    {
        if (CurrentFile() is { } path)
            Reveal(path);
    }

    internal void CopyPath()
    {
        if (CurrentFile() is not { } path)
            return;
        try
        {
            SetClipboardText(path);
            ShowStatus($"Caminho copiado: {path}");
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            ShowStatus($"Não deu para copiar o caminho: {ex.Message}");
        }
    }

    /// <summary>Recorta as faixas de uma cor só em volta da imagem (dentro do recorte atual).</summary>
    internal void TrimBorders()
    {
        CommitText();
        var crop = _document.Crop;
        var trimmed = _document.Pixels.TrimBorders(crop);
        if (trimmed.IsEmpty)
            ShowStatus("A imagem é toda de uma cor só: não há o que aparar");
        else if (trimmed == crop)
            ShowStatus("Não há bordas de uma cor só para aparar");
        else
        {
            _document.SetCrop(trimmed);
            ShowStatus($"Bordas aparadas: {trimmed.Width} × {trimmed.Height} px");
        }
    }

    /// <summary>Abre os ajustes com prévia na imagem; ao aplicar, refaz na resolução inteira.</summary>
    private void AskAdjust()
    {
        CommitText();
        _canvas.CancelGesture();
        var playing = IsAnimating;
        Pause(); // a prévia ocupa o lugar do quadro mostrado
        var settings = AdjustDialog.Ask(this, _document.FramePixels(_frame), frame => _canvas.LiveFrame = frame);
        _canvas.LiveFrame = null;
        if (settings is not null && !settings.IsNeutral)
            ApplyAdjustments(settings);
        if (playing)
            Play();
    }

    internal void ApplyAdjustments(Adjustments settings)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            _document.Adjust(settings.Apply); // num GIF animado, todos os quadros
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
        ShowStatus("Ajustes aplicados (Ctrl+Z desfaz)");
    }

    // Painel de informações

    internal void ToggleInfo()
    {
        _infoOpen = !_infoOpen;
        InfoPanel.Visibility = _infoOpen && _beforeFullScreen is null ? Visibility.Visible : Visibility.Collapsed;
        UpdateInfo();
        // O painel tira (ou devolve) largura da imagem: ajustando à janela, reajusta depois do novo layout
        // (antes a foto ficava no tamanho de antes, com barras de rolagem).
        Dispatcher.InvokeAsync(Refit, DispatcherPriority.Loaded);
    }

    /// <summary>Refaz as linhas do painel (só se ele está aberto): arquivo, tamanho, data, câmera, exposição e local.</summary>
    private void UpdateInfo()
    {
        if (!_infoOpen)
            return;
        InfoRows.Children.Clear();
        var path = _document.Path;
        var file = path is not null && File.Exists(path) ? new FileInfo(path) : null;
        var pixels = _document.Pixels;
        AddInfo("Arquivo", file?.Name ?? "Captura ainda não salva");
        AddInfo("Pasta", file?.DirectoryName);
        var megapixels = (double)pixels.Width * pixels.Height / 1_000_000;
        AddInfo("Dimensões", $"{pixels.Width} × {pixels.Height} px" + (megapixels >= 1 ? $" ({megapixels.ToString("0.#", Portuguese)} MP)" : ""));
        if (_pages > 1)
            AddInfo("Páginas", $"{_pages} (o editor mostra só a primeira)");
        if (file is not null)
        {
            AddInfo("Tamanho do arquivo", FormatSize(file.Length));
            AddInfo("Formato", file.Extension.TrimStart('.').ToUpperInvariant());
            AddInfo("Modificado em", file.LastWriteTime.ToString("d 'de' MMMM 'de' yyyy, HH:mm", Portuguese));
        }
        var photo = PhotoInfo.Read(_document.Metadata);
        AddInfo("Tirada em", photo.Taken);
        AddInfo("Câmera", photo.Camera);
        AddInfo("Lente", photo.Lens);
        AddInfo("Exposição", photo.Exposure);
        if (photo.Location is not { } place)
        {
            if (photo.Camera is not null)
                AddInfo("Local", "sem localização");
            return;
        }
        AddInfo("Local", string.Create(CultureInfo.InvariantCulture, $"{place.Latitude:0.00000}, {place.Longitude:0.00000}"));
        if (file is not null && ImageFiles.IsJpeg(file.FullName))
        {
            var remove = new Button
            {
                Style = (Style)FindResource("ActionButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-8, 4, 0, 0),
                Foreground = LinkBrush,
                Content = "Remover localização",
                ToolTip = "Tira do arquivo o lugar onde a foto foi tirada, sem mexer na foto",
            };
            remove.Click += (_, _) => RemoveLocation(confirm: true);
            InfoRows.Children.Add(remove);
        }
        else
        {
            AddInfo(null, "Ao salvar uma cópia (Ctrl+Shift+S), ela sai sem a localização.");
        }
    }

    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly Brush DimBrush = Ui.Theme.Dim;
    private static readonly Brush LinkBrush = Ui.Theme.AccentText;

    private void AddInfo(string? label, string? value)
    {
        if (value is null)
            return;
        if (label is not null)
            InfoRows.Children.Add(new TextBlock { Text = label, Foreground = DimBrush, FontSize = 11, Margin = new Thickness(0, 10, 0, 1) });
        InfoRows.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = label is null ? 11.5 : 12.5,
            Foreground = label is null ? DimBrush : Brushes.White,
            Margin = new Thickness(0, label is null ? 4 : 0, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });
    }

    /// <summary>Tira o GPS do JPEG aberto direto no arquivo, sem recodificar a foto.</summary>
    internal void RemoveLocation(bool confirm)
    {
        if (CurrentFile() is not { } path)
            return;
        if (confirm && DarkMessage.Ask(this, "Remover a localização?", Path.GetFileName(path),
                "A foto não muda; só some do arquivo o lugar onde ela foi tirada.",
                MessageBoxResult.Cancel, ("Remover", MessageBoxResult.Yes), ("Cancelar", MessageBoxResult.Cancel)) != MessageBoxResult.Yes)
            return;
        try
        {
            if (ImageFiles.WithoutLocation(File.ReadAllBytes(path)) is not { } stripped)
            {
                ShowStatus("A foto não tem localização no EXIF");
                return;
            }
            SafeFile.WriteAllBytes(path, stripped);
            _document.Metadata = ImageFiles.MetadataOf(path); // salvar depois também não traz o GPS de volta
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Falha ao tirar a localização de {path}", ex);
            DarkMessage.Tell(this, "Não deu para alterar o arquivo", ex.Message);
            return;
        }
        Log.Info($"Editor: localização removida de {path}");
        UpdateInfo();
        ShowStatus("Localização removida do arquivo");
    }

    /// <summary>Abre o lote com as imagens da pasta (a aberta já selecionada); captura sem arquivo abre a lista vazia.</summary>
    private void OpenBatch()
    {
        CommitText();
        if (_document.Path is { } path && File.Exists(path))
            Batch.BatchWindow.Open(FolderFiles(path, refresh: true), select: Path.GetFullPath(path));
        else
            Batch.BatchWindow.Open([]);
    }

    /// <summary>Clique direito na imagem: o que se faz com o arquivo, como num visualizador.</summary>
    private ContextMenu BuildImageMenu()
    {
        var menu = Ui.Theme.Menu();
        MenuItem Add(string header, Action action, string? gesture = null)
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        var copy = Add("Copiar imagem", Copy, "Ctrl+C");
        var copyFrame = Add("Copiar só este quadro", CopyShownFrame);
        var copyText = Add("Copiar texto (OCR)", () => CopyText(), "Ctrl+Shift+C");
        var copyTable = Add("Copiar como tabela (OCR)", () => CopyText(table: true), "Ctrl+Shift+T");
        Add("Imprimir…", PrintImage, "Ctrl+P");
        var copyPath = Add("Copiar caminho", CopyPath);
        var reveal = Add("Mostrar no Explorer", RevealFile);
        menu.Items.Add(new Separator());
        Add("Girar para a direita", () => Rotate(clockwise: true), "Ctrl+R");
        Add("Girar para a esquerda", () => Rotate(clockwise: false), "Ctrl+Shift+R");
        Add("Aparar bordas", TrimBorders);
        Add("Ajustes…", AskAdjust, "Ctrl+E");
        var flatten = Add("Achatar as anotações", Flatten, "Ctrl+Shift+E");
        Add("Informações", ToggleInfo, "I");
        Add("Converter ou juntar em PDF…", OpenBatch);
        Add("Abrir no quadro", OpenOnBoard, "Ctrl+B");
        var pointer = Add("Mostrar o ponteiro da captura", ToggleCapturedPointer, "Ctrl+M");
        menu.Items.Add(new Separator());
        var delete = Add("Mover para a Lixeira", () => DeleteCurrentFile(confirm: true), "Delete");
        menu.Opened += (_, _) =>
        {
            var onDisk = _document.Path is { } path && File.Exists(path);
            copyPath.IsEnabled = reveal.IsEnabled = delete.IsEnabled = onDisk;
            flatten.IsEnabled = _document.CanFlatten;
            copy.Header = _canvas.Area is not null ? "Copiar o trecho marcado" : CopiesGif ? "Copiar GIF" : "Copiar imagem";
            copyFrame.Visibility = CopiesGif ? Visibility.Visible : Visibility.Collapsed;
            copyText.Header = _canvas.Area is null ? "Copiar texto (OCR)" : "Copiar o texto do trecho (OCR)";
            copyTable.Header = _canvas.Area is null ? "Copiar como tabela (OCR)" : "Copiar o trecho como tabela (OCR)";
            pointer.Visibility = _capturedPointer is null && !ShowsCapturedPointer ? Visibility.Collapsed : Visibility.Visible;
            pointer.Header = ShowsCapturedPointer ? "Esconder o ponteiro da captura" : "Mostrar o ponteiro da captura";
        };
        return menu;
    }


    // Moldura

    private FrameStyle _lastFrame = new(); // a tecla F volta com a última moldura escolhida
    private System.Windows.Controls.Primitives.Popup? _framePanel;
    private DateTime _framePanelClosedAt;
    private readonly List<(RadioButton Button, Func<FrameStyle, bool> Matches)> _frameOptions = [];
    private bool _syncingFrame;

    private void SetFrame(FrameStyle? frame)
    {
        CommitText();
        if (frame is not null)
            _lastFrame = frame;
        _document.SetFrame(frame);
        SyncFramePanel();
        // A margem muda o tamanho: reajusta para a imagem inteira continuar à vista.
        Dispatcher.InvokeAsync(() => FitToWindow(maxZoom: 1), DispatcherPriority.Loaded);
    }

    /// <summary>Muda uma opção da moldura (sem moldura, liga a última usada com a mudança).</summary>
    internal void ChangeFrame(Func<FrameStyle, FrameStyle> change)
    {
        if (!_syncingFrame)
            SetFrame(change(_document.Frame ?? _lastFrame));
    }

    /// <summary>O botão da moldura liga a moldura (se estava sem) e abre o painel com as opções.</summary>
    internal void OpenFramePanel()
    {
        // O clique no botão com o painel aberto já fechou o painel: não reabre.
        if (DateTime.UtcNow - _framePanelClosedAt < TimeSpan.FromMilliseconds(250))
            return;
        _framePanel ??= BuildFramePanel();
        if (_document.Frame is null)
            SetFrame(_lastFrame);
        SyncFramePanel();
        _framePanel.IsOpen = true;
    }

    internal bool FramePanelOpen => _framePanel?.IsOpen == true;

    /// <summary>O conteúdo do painel, para os testes desenharem sem abrir o popup (que iria para a tela).</summary>
    internal FrameworkElement FramePanelContent
    {
        get
        {
            _framePanel ??= BuildFramePanel();
            SyncFramePanel();
            return (FrameworkElement)_framePanel.Child;
        }
    }

    private System.Windows.Controls.Primitives.Popup BuildFramePanel()
    {
        var content = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
        TextBlock Title(string text) => new() { Text = text, Foreground = DimBrush, FontSize = 11.5, Margin = new Thickness(2, 10, 0, 4) };

        content.Children.Add(Title("Fundo"));
        var swatches = new WrapPanel { Width = 6 * 36 };
        for (var i = 0; i < Framing.Backgrounds.Length; i++)
        {
            var index = i;
            var button = new RadioButton
            {
                GroupName = "FrameBackground",
                Style = (Style)FindResource("BackdropTile"),
                ToolTip = Framing.Backgrounds[i].Name,
                Content = new Border
                {
                    Width = 28,
                    Height = 22,
                    CornerRadius = new CornerRadius(5),
                    Background = Framing.Swatch(i),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
                    BorderThickness = new Thickness(1),
                },
            };
            button.Checked += (_, _) => ChangeFrame(f => f with { Background = index });
            _frameOptions.Add((button, f => f.Background == index));
            swatches.Children.Add(button);
        }
        content.Children.Add(swatches);
        AddFrameChoice(content, Title("Margem"), Framing.MarginNames, f => f.Margin, (f, v) => f with { Margin = v });
        AddFrameChoice(content, Title("Cantos"), Framing.CornerNames, f => f.Corners, (f, v) => f with { Corners = v });
        AddFrameChoice(content, Title("Sombra"), Framing.ShadowNames, f => f.Shadow, (f, v) => f with { Shadow = v });
        AddFrameChoice(content, Title("Proporção da imagem final"), Framing.RatioNames, f => f.Ratio, (f, v) => f with { Ratio = v });

        var off = new Button { Style = (Style)FindResource("ActionButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 10, 0, 0) };
        off.Content = new TextBlock { Text = "Tirar a moldura (F)", Foreground = LinkBrush };
        content.Children.Add(off);

        var panel = new Border
        {
            Background = Ui.Theme.Floating,
            BorderBrush = Ui.Theme.LineStrong,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 4, 14, 14),
            Child = content,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.5 },
        };
        // O painel abre numa janela à parte: fonte e cor não vêm do editor sozinhas.
        System.Windows.Documents.TextElement.SetFontFamily(panel, FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(panel, FontSize);
        System.Windows.Documents.TextElement.SetForeground(panel, Brushes.White);
        Ui.Theme.Use(panel);
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            Child = panel,
            PlacementTarget = FrameButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade,
        };
        popup.Closed += (_, _) => _framePanelClosedAt = DateTime.UtcNow;
        off.Click += (_, _) =>
        {
            popup.IsOpen = false;
            SetFrame(null);
        };
        return popup;
    }

    private void AddFrameChoice(Panel content, TextBlock title, string[] names, Func<FrameStyle, int> read, Func<FrameStyle, int, FrameStyle> write)
    {
        content.Children.Add(title);
        var row = new Ui.ChoicePanel();
        for (var i = 0; i < names.Length; i++)
        {
            var value = i;
            var button = new RadioButton
            {
                GroupName = "Frame" + title.Text,
                Style = Ui.Theme.Choice,
                Focusable = false,
                Content = names[i],
            };
            button.Checked += (_, _) => ChangeFrame(f => write(f, value));
            _frameOptions.Add((button, f => read(f) == value));
            row.Children.Add(button);
        }
        content.Children.Add(row);
    }

    /// <summary>O painel marca as opções da moldura atual (ou da última usada).</summary>
    private void SyncFramePanel()
    {
        if (_framePanel is null)
            return;
        var frame = _document.Frame ?? _lastFrame;
        _syncingFrame = true;
        try
        {
            foreach (var (button, matches) in _frameOptions)
                button.IsChecked = matches(frame);
        }
        finally
        {
            _syncingFrame = false;
        }
    }

    // Texto

    private void BeginText(Point imagePoint, int? editing)
    {
        CommitText();
        var existing = editing is int index ? _document.Annotations[index] as TextAnnotation : null;
        _canvas.Select(null);
        _textEditing = editing;
        if (existing is not null)
            ShowTextStyle(existing);
        _canvas.HiddenIndex = editing;
        var start = existing ?? new TextAnnotation(imagePoint, "", _canvas.Color, _textBar.Size, _textLook, _textFont, _textBold);
        var typing = new TypingBox(TextLayer, _canvas.FromImage, () => _canvas.DipsPerPixel, Ui.Theme.Accent,
            new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), enterCommits: true, start, RoomForText);
        typing.Finished += CommitText;
        WireTextSize(typing);
        _typing = typing;
        UpdateTextBar();
    }

    /// <summary>De <paramref name="position"/>, o começo do texto em digitação, até a borda direita da imagem; começando à direita dela, não há borda.</summary>
    private double RoomForText(Point position)
    {
        var room = _document.Crop.Right - position.X;
        return room > 0 ? room : double.PositiveInfinity;
    }

    internal void CommitText() => EndText(commit: true);

    /// <summary>Ctrl+Shift+&gt; e &lt; mudam a letra digitando, e o campo do tamanho pega o foco sem confirmar o texto.</summary>
    private void WireTextSize(TypingBox typing)
    {
        typing.StaysOpenFor = focus => _textBar.Owns(focus);
        typing.Box.PreviewKeyDown += (_, e) =>
        {
            if (_textBar.HandleKey(e.Key, TextStyleBar.Modifiers))
                e.Handled = true;
        };
    }

    // As alças da caixa de digitação ficam no TypingBox; estes repassam para os testes.

    /// <summary>As alças da caixa de digitação aberta: a de mover, os quatro cantos e os dois lados.</summary>
    internal IReadOnlyList<Border> TextGrips => _typing?.Grips ?? [];

    /// <summary>O tamanho da caixa de digitação em pixels da imagem.</summary>
    internal Vector TypedBox(TextBox box) => _typing?.BoxSize ?? default;

    /// <summary>A largura do texto em digitação (pixels da imagem): a escolhida, ou a da caixa enquanto ela segue o texto.</summary>
    internal double TypedWidth(TextBox box) => _typing?.CurrentWidth ?? 0;

    /// <summary>O mouse está na caixa de digitação ou numa das alças dela (o clique é delas, não do fundo).</summary>
    private bool OverTextBox => _typing?.IsMouseOver == true;

    internal void MoveTypedText(TextBox box, Point position) => _typing?.Move(position);

    internal void WidenTypedText(TextBox box, Handle handle, Point startPosition, double startWidth, double dx) =>
        _typing?.Widen(handle, startPosition, startWidth, dx);

    internal void ScaleTypedText(TextBox box, Handle corner, Point startPosition, double startSize, double startWidth, Vector startBox, Vector delta) =>
        _typing?.ScaleCorner(corner, startPosition, startSize, startWidth, startBox, delta);

    private void EndText(bool commit)
    {
        if (_typing is not { } typing)
            return;
        _typing = null; // antes de fechar a caixa: a perda de foco chama de novo
        typing.Close();
        _canvas.HiddenIndex = null;
        if (commit)
        {
            var annotation = typing.Result;
            var text = annotation.Text;
            // O índice só vale se ainda aponta para um texto (o documento pode ter mudado com a caixa aberta).
            if (_textEditing is int index && index < _document.Annotations.Count && _document.Annotations[index] is TextAnnotation)
            {
                if (text.Length == 0)
                {
                    _document.Remove(index);
                }
                else
                {
                    if (annotation != _document.Annotations[index])
                        _document.Replace(index, annotation);
                    _canvas.Select(index);
                }
            }
            else if (text.Length > 0)
            {
                _document.Add(annotation);
                _canvas.Select(_document.Annotations.Count - 1); // selecionado: a barra e a alça já valem para ele
            }
        }
        UpdateTextBar();
        _canvas.Focus();
    }

    // Copiar, salvar, arrastar

    private (BitmapSource Image, byte[] Png) Export()
    {
        CommitText();
        var image = EditorRenderer.Render(_document, _frame); // num GIF animado, o quadro mostrado
        return (image, CaptureOutput.EncodePng(image));
    }

    /// <summary>Ctrl+P: imprime a imagem editada inteira (com anotações e moldura), numa página, sem ampliar.</summary>
    internal void PrintImage()
    {
        var (image, _) = Export();
        var title = _document.Path is { } path ? Path.GetFileName(path) : AppInfo.Name;
        try
        {
            if (Print(image, title))
                ShowStatus("Enviada para a impressora");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Printing.PrintSystemException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Falha ao imprimir", ex);
            ShowHint("Não deu para imprimir: confira se há uma impressora instalada.");
        }
    }

    /// <summary>Ctrl+C: a imagem editada (um GIF animado, inteiro); com um trecho marcado, só ele.</summary>
    internal void Copy()
    {
        if (_canvas.Area is { } area)
        {
            CopyArea(area);
            return;
        }
        var selected = _canvas.SelectedAnnotations;
        if (!CopyImage(out var problem))
        {
            if (problem is not null)
                ShowHint($"Não deu para copiar: {problem}");
            return;
        }
        // A anotação selecionada vai junto para o Ctrl+V deste editor (outros programas recebem a imagem).
        // Uma cópia, não a própria: a pixelização e o desfoque usam a instância como chave de um cache que
        // segura a imagem inteira, e ela ficaria na memória depois de fechar o editor.
        if (selected.Count == 0)
            AnnotationClipboard.Forget();
        else
            AnnotationClipboard.HoldFromEditor(selected, _document.Pixels, ClipboardVersion());
        ShowStatus(CopiesGif ? $"GIF copiado, com os {_document.FrameCount} quadros" : "Copiada para a área de transferência");
        ShowHint(selected.Count == 0 ? (CopiesGif ? "GIF copiado · é só colar com Ctrl+V" : "Copiada · é só colar com Ctrl+V") : $"{(CopiesGif ? "GIF copiado" : "Copiada")} · aqui e no quadro, Ctrl+V cola uma cópia da anotação selecionada", seconds: 1.8);
    }

    private const string ClipboardBusy = "a área de transferência está ocupada por outro programa. Tente de novo.";

    /// <summary>"Copiar" leva a animação inteira: um GIF animado, menos quando a pessoa salvou o quadro em PNG ou JPEG.</summary>
    private bool CopiesGif => _document.IsAnimated && (_document.Path is not { } path || IsGif(path));

    private (int Version, string Path)? _copiedGif; // copiar de novo sem ter mudado nada não monta outro

    /// <summary>
    /// Copia o GIF editado como arquivo, como o de uma gravação: a área de transferência não tem um formato de imagem
    /// animada, e é do arquivo que o WhatsApp, o Discord e o e-mail tiram os quadros (2.16.0; antes ia só o quadro
    /// mostrado, em PNG). Sem mudanças por salvar vai o próprio arquivo; senão, um temporário com o nome dele.
    /// </summary>
    private bool CopyGif(out string? problem)
    {
        problem = null;
        try
        {
            string file;
            if (_document.Version == _savedVersion && HasFile)
            {
                file = _document.Path!;
            }
            else if (_copiedGif is { } last && last.Version == _document.Version && File.Exists(last.Path))
            {
                file = last.Path;
            }
            else
            {
                if (EncodeWithProgress("Copiando o GIF") is not { } gif)
                {
                    ShowStatus("Cópia do GIF cancelada");
                    return false;
                }
                // Um arquivo novo a cada cópia: o anterior pode estar sendo enviado. O TempCaptures apaga depois de 2 dias.
                Directory.CreateDirectory(TempCaptures.Folder);
                var name = _document.Path is { } path ? Path.GetFileNameWithoutExtension(path) : CaptureOutput.NewName();
                file = Path.Combine(TempCaptures.Folder, name + ".gif");
                for (var i = 2; File.Exists(file); i++)
                    file = Path.Combine(TempCaptures.Folder, $"{name} ({i}).gif");
                File.WriteAllBytes(file, gif);
                _copiedGif = (_document.Version, file);
            }
            SetClipboardFiles([file]);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OutOfMemoryException)
        {
            Log.Error("Falha ao copiar o GIF do editor", ex);
            problem = ClipboardBusy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error("Falha ao montar o GIF para copiar", ex);
            problem = ex.Message;
        }
        return false;
    }

    /// <summary>Num GIF animado, o quadro mostrado como imagem parada (o que o Ctrl+C fazia antes da 2.16.0).</summary>
    internal void CopyShownFrame()
    {
        var (image, png) = Export();
        try
        {
            SetClipboardImage(image, png);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OutOfMemoryException)
        {
            Log.Error("Falha ao copiar o quadro", ex);
            ShowHint($"Não deu para copiar: {ClipboardBusy}");
            return;
        }
        AnnotationClipboard.Forget();
        ShowStatus($"Quadro {_frame + 1} copiado como imagem");
    }

    /// <summary>
    /// Copia a imagem editada inteira (ou o GIF). False se não deu, com o motivo em <paramref name="problem"/>; sem
    /// motivo, a pessoa cancelou a montagem do GIF.
    /// </summary>
    private bool CopyImage(out string? problem)
    {
        CommitText();
        if (CopiesGif)
            return CopyGif(out problem); // não conta como salvar: fechar ainda pergunta, porque o arquivo copiado é temporário
        problem = null;
        var (image, png) = Export();
        try
        {
            SetClipboardImage(image, png);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OutOfMemoryException)
        {
            Log.Error("Falha ao copiar a imagem do editor", ex);
            problem = ClipboardBusy;
            return false;
        }
        // Numa captura, copiar é usar (como no Shottr): fechar não pergunta. Numa imagem do PC o arquivo
        // continua como estava, então fechar ou trocar de imagem ainda pergunta se salva (a rotação não some calada).
        if (IsCapture && !_document.IsAnimated) // de um GIF salvo em PNG, a cópia é um quadro só
            MarkClean();
        return true;
    }

    /// <summary>Copia só o trecho marcado com a seleção, com as anotações, sem recortar a imagem.</summary>
    internal void CopyArea(Rect area)
    {
        var (image, _) = Export();
        var part = OutputPart(image, area);
        try
        {
            SetClipboardImage(part, CaptureOutput.EncodePng(part));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OutOfMemoryException)
        {
            Log.Error("Falha ao copiar o trecho", ex);
            ShowHint("Não deu para copiar: a área de transferência está ocupada por outro programa. Tente de novo.");
            return;
        }
        AnnotationClipboard.Forget();
        ShowStatus($"Trecho copiado: {part.PixelWidth} × {part.PixelHeight} px");
        ShowHint($"Trecho copiado ({part.PixelWidth} × {part.PixelHeight}) · é só colar com Ctrl+V", seconds: 1.8);
    }

    /// <summary>Enter com um trecho marcado: recorta nele.</summary>
    internal void CropToArea(Rect area)
    {
        var crop = _document.Pixels.Clamp(area).Intersect(_document.Crop);
        if (crop.Width < 3 || crop.Height < 3)
            return;
        _document.SetCrop(crop);
        ShowStatus($"Recortada no trecho: {crop.Width} × {crop.Height} px (Ctrl+Z desfaz)");
    }

    private bool _areaHint; // o aviso embaixo da imagem é o do trecho marcado

    /// <summary>Marcou um trecho: o aviso diz o que dá para fazer com ele; desmarcou, o aviso sai.</summary>
    private void OnAreaChanged()
    {
        if (_canvas.Area is { } area)
        {
            var size = _document.Pixels.Clamp(area).Intersect(_document.Crop);
            ShowHint($"Trecho de {size.Width} × {size.Height}  ·  Ctrl+C copia só ele  ·  Enter recorta  ·  Ctrl+Shift+C lê o texto  ·  Esc desmarca", seconds: 0);
            _areaHint = true;
        }
        else if (_areaHint)
        {
            _areaHint = false;
            HideHint();
        }
    }

    /// <summary>A parte da imagem final que corresponde a <paramref name="area"/> (em pixels da imagem base).</summary>
    private BitmapSource OutputPart(BitmapSource image, Rect area)
    {
        // Da imagem para a saída: menos o canto da tela, mais a margem da moldura.
        var extent = _document.Extent;
        var (padX, padY) = _document.FrameInset;
        var left = Math.Clamp((int)Math.Floor(area.X - extent.X + padX), 0, image.PixelWidth - 1);
        var top = Math.Clamp((int)Math.Floor(area.Y - extent.Y + padY), 0, image.PixelHeight - 1);
        var right = Math.Clamp((int)Math.Ceiling(area.Right - extent.X + padX), left + 1, image.PixelWidth);
        var bottom = Math.Clamp((int)Math.Ceiling(area.Bottom - extent.Y + padY), top + 1, image.PixelHeight);
        var part = new CroppedBitmap(image, new Int32Rect(left, top, right - left, bottom - top));
        part.Freeze();
        return part;
    }

    /// <summary>
    /// OCR de um trecho: arrastar sobre o texto copia só ele (um clique lê a imagem inteira; Esc ou o
    /// botão de novo desistem). Com um trecho já marcado pela seleção, lê ele direto. QR codes viram o conteúdo deles.
    /// Como tabela (Ctrl+Shift+T), as colunas saem separadas, para colar em células.
    /// </summary>
    private void CopyText(bool table = false)
    {
        CommitText();
        if (_canvas.IsPicking)
        {
            _canvas.CancelPick();
            return;
        }
        if (_canvas.Area is { } marked)
        {
            CopyTextFrom(marked, table);
            return;
        }
        ShowHint($"Arraste sobre {(table ? "a tabela" : "o texto")} que quer copiar  ·  um clique lê a imagem toda  ·  Esc desiste", seconds: 0);
        _canvas.PickArea(area =>
        {
            HideHint();
            if (area is { } picked)
                CopyTextFrom(picked, table);
        });
    }

    /// <summary>Lê o texto de <paramref name="area"/> (em pixels da imagem) na imagem editada, em segundo plano.</summary>
    internal void CopyTextFrom(Rect area, bool table = false)
    {
        var (image, _) = Export();
        var part = OutputPart(image, area);
        ShowStatus("Lendo o texto…");
        if (table)
        {
            Task.Run(() => ReadTable(part)).ContinueWith(task => Dispatcher.BeginInvoke(() => ShowRecognizedTable(task)), TaskScheduler.Default);
            return;
        }
        Task.Run(async () =>
        {
            var code = TextRecognition.ReadCode(part);
            return (Code: code, Text: code ?? await TextRecognition.RecognizeAsync(part, JoinOcrLines, OcrLanguage));
        }).ContinueWith(task => Dispatcher.BeginInvoke(() => ShowRecognized(task)), TaskScheduler.Default);
    }

    /// <summary>O OCR da tabela; os testes trocam (o idioma pode não estar instalado).</summary>
    internal static Func<BitmapSource, Task<OcrTable>> ReadTable { get; set; } = part => TextRecognition.RecognizeTableAsync(part, OcrLanguage);

    private void ShowRecognizedTable(Task<OcrTable> task)
    {
        // Sem colunas (ou com erro), o mesmo caminho do texto comum.
        if (task.Exception is not null || !task.Result.IsTable)
        {
            ShowRecognized(task.ContinueWith(t => ((string?)null, t.GetAwaiter().GetResult().ToText()), TaskContinuationOptions.ExecuteSynchronously),
                "Não achei colunas aí: copiado como texto comum.");
            return;
        }
        if (_closed)
            return;
        var table = task.Result;
        RecognizedText = table.ToText();
        if (!ClipboardText.Copy(table))
        {
            ShowStatus("A tabela não foi copiada");
            return;
        }
        ShowStatus("Tabela copiada para a área de transferência");
        ShowHint($"Tabela copiada: {table.Rows.Count} linhas × {table.Columns} colunas  ·  {table.UnreadNote ?? "cole no Excel, no Word ou no e-mail"}");
    }

    /// <param name="hint">O aviso depois de copiar; sem ele, o começo do texto.</param>
    private void ShowRecognized(Task<(string? Code, string Text)> task, string? hint = null)
    {
        if (_closed)
            return;
        if (task.Exception is { } error)
        {
            var reason = error.InnerException ?? error;
            Log.Error("Falha no OCR do editor", reason);
            ShowStatus("Não deu para ler o texto");
            ShowHint($"Não deu para ler o texto: {reason.Message}");
            return;
        }
        var (code, text) = task.Result;
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowStatus("Nenhum texto encontrado");
            ShowHint("Nenhum texto encontrado aí. Tente uma área maior ou com mais contraste.");
            return;
        }
        RecognizedText = text;
        try
        {
            SetClipboardText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            // Outro programa segurando a área de transferência: sem isto, a barra ficava em "Lendo o texto…".
            Log.Error("Falha ao copiar o texto lido no editor", ex);
            ShowStatus("Não deu para copiar o texto");
            ShowHint("Não deu para copiar o texto: a área de transferência está ocupada por outro programa. Tente de novo.");
            return;
        }
        // A barra de baixo ainda dizia "Lendo o texto…" depois de terminar.
        ShowStatus(code is not null ? "Código copiado para a área de transferência" : "Texto copiado para a área de transferência");
        var preview = text.ReplaceLineEndings(" ");
        ShowHint(hint ?? (code is not null ? $"Código copiado: {preview}" : $"Copiado ({text.Length} caracteres): {preview}"));
    }

    /// <summary>O último texto lido pelo OCR (para os testes conferirem sem mexer na área de transferência).</summary>
    internal string? RecognizedText { get; private set; }

    private readonly DispatcherTimer _hintTimer = new();

    /// <summary>Aviso flutuante embaixo da imagem; some depois de <paramref name="seconds"/> (0 = fica até sair).</summary>
    private void ShowHint(string text, double seconds = 4)
    {
        _areaHint = false; // quem mostra o do trecho marca de novo logo depois
        HintText.Text = text;
        _hintTimer.Stop();
        HintBar.Visibility = Visibility.Visible;
        HintBar.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        if (seconds <= 0)
            return;
        _hintTimer.Interval = TimeSpan.FromSeconds(seconds);
        _hintTimer.Tick -= OnHintTimer;
        _hintTimer.Tick += OnHintTimer;
        _hintTimer.Start();
    }

    private void OnHintTimer(object? sender, EventArgs e) => HideHint();

    private void HideHint()
    {
        _hintTimer.Stop();
        if (!HintBar.IsVisible)
            return;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) =>
        {
            if (HintBar.Opacity == 0)
                HintBar.Visibility = Visibility.Collapsed;
        };
        HintBar.BeginAnimation(OpacityProperty, fade);
    }

    private bool Save()
    {
        CommitText();
        var path = _document.Path;
        var exists = path is not null && File.Exists(path);
        if (exists)
        {
            if (!CanSaveTo(path!))
                return SaveAs(); // WebP, HEIC...: o Windows lê, mas não grava nesses formatos
            if (_pages > 1)
            {
                // Gravar por cima apagaria as outras páginas: o editor só mostra a primeira.
                ShowHint($"Este TIFF tem {_pages} páginas e o editor só mexe na primeira: salve uma cópia (o original fica intacto).", seconds: 6);
                return SaveAs();
            }
            if (_document.Version == _savedVersion)
            {
                ShowStatus("Nenhuma alteração para salvar");
                return true;
            }
            if (!_overwriteConfirmed && NeedsOverwriteConfirmation(path!))
            {
                var answer = DarkMessage.Ask(this, "Substituir o arquivo original?", Path.GetFileName(path!), path,
                    MessageBoxResult.Cancel, destructive: true, ("Substituir", MessageBoxResult.Yes), ("Salvar uma cópia", MessageBoxResult.No), ("Cancelar", MessageBoxResult.Cancel));
                if (answer == MessageBoxResult.Cancel)
                    return false;
                if (answer == MessageBoxResult.No)
                    return SaveAs();
                _overwriteConfirmed = true;
            }
        }
        try
        {
            if (exists && LosslessJpeg(path!) is { } turned)
            {
                SafeFile.WriteAllBytes(path!, turned);
                MarkSaved(lossless: true);
                return true;
            }
            if (exists && IsGif(path!))
            {
                if (!WriteGif(path!))
                    return false;
                MarkSaved();
                return true;
            }
            var image = EditorRenderer.Render(_document, _frame);
            if (exists)
            {
                SafeFile.WriteAllBytes(path!, ImageFiles.Encode(image, path!, _document.Metadata, JpegQuality()));
            }
            else
            {
                _document.Path = CaptureOutput.SaveFile(image, CaptureFolders.Current(SaveFolder));
                _folder = null;
            }
            _fileOrientation = null; // o arquivo agora tem os pixels do editor, já de pé
            MarkSaved();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar a imagem editada", ex);
            DarkMessage.Tell(this, "Não deu para salvar", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// O botão "Salvar e fechar": salva (ou abre o "Salvar como", nos formatos que o Windows não grava), copia a
    /// imagem editada para a área de transferência e fecha a janela. Se salvar não deu (Cancelar, erro), a janela
    /// fica; se a cópia falhar (área de transferência ocupada), também fica, já salva, com o aviso. O Ctrl+S
    /// continua só salvando.
    /// </summary>
    internal void SaveAndClose()
    {
        if (!Save())
            return;
        if (!CopyImage(out var problem))
        {
            ShowHint(problem is null ? "Salvo, mas a cópia foi cancelada." : $"Salva, mas não deu para copiar: {problem}");
            return;
        }
        Log.Info($"Editor fechado pelo \"Salvar e fechar\": imagem salva em {_document.Path} e copiada");
        Close();
    }

    private bool SaveAs()
    {
        CommitText();
        var current = _document.Path;
        var jpeg = current is not null ? ImageFiles.IsJpeg(current) : CaptureOutput.Extension == ".jpg";
        var dialog = new SaveFileDialog
        {
            Title = _document.IsAnimated ? "Salvar GIF como" : "Salvar imagem como",
            // Num GIF animado, PNG e JPEG levam só o quadro mostrado; GIF, a animação inteira.
            Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg|GIF (*.gif)|*.gif",
            FilterIndex = _document.IsAnimated || (current is not null && IsGif(current)) ? 3 : jpeg ? 2 : 1,
            FileName = current is null ? CaptureOutput.NewName() : Path.GetFileNameWithoutExtension(current),
            InitialDirectory = current is null ? CaptureFolders.ForDialog(SaveFolder) : Path.GetDirectoryName(current),
            AddExtension = true,
        };
        if (dialog.ShowDialog(this) != true)
            return false;
        // Só grava formatos que sabe codificar (um "foto.webp" digitado vira "foto.png").
        var target = CanSaveTo(dialog.FileName) ? dialog.FileName : Path.ChangeExtension(dialog.FileName, ".png");
        // O diálogo perguntou sobre o nome digitado; se a extensão mudou e o novo nome já existe, pergunta de novo.
        if (!string.Equals(target, dialog.FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(target)
            && DarkMessage.Ask(this, "Substituir o arquivo?", Path.GetFileName(target),
                "O Windows não grava nesse formato, então a imagem sai em PNG, e esse arquivo já existe.",
                MessageBoxResult.Cancel, destructive: true, ("Substituir", MessageBoxResult.Yes), ("Cancelar", MessageBoxResult.Cancel)) != MessageBoxResult.Yes)
            return false;
        try
        {
            if (!IsGif(target))
                SafeFile.WriteAllBytes(target, ImageFiles.Encode(EditorRenderer.Render(_document, _frame), target, _document.Metadata, JpegQuality()));
            else if (!WriteGif(target))
                return false;
            _document.Path = target;
            _folder = null;
            _overwriteConfirmed = true; // o próprio diálogo já perguntou se podia substituir
            _fileOrientation = null;
            _pages = 1; // a cópia tem uma página só: o Ctrl+S já pode gravar nela
            MarkSaved();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar como", ex);
            DarkMessage.Tell(this, "Não deu para salvar", ex.Message);
            return false;
        }
    }

    private void MarkSaved(bool lossless = false)
    {
        _savedVersion = _document.Version;
        MarkClean();
        // Sem anotação, recorte nem moldura, o arquivo agora é a própria base (girada, ajustada): nada a guardar à parte.
        if (_cleanState is { Annotations.Count: 0, Frame: null } state && state.Crop == state.Pixels.Full)
            _filePixels = state.Pixels;
        UpdateTitle();
        UpdateInfo();
        ShowStatus(lossless ? $"Salva sem perder qualidade (só a orientação mudou): {_document.Path}" : $"Salva em {_document.Path}");
        ShowHint(lossless ? "Salva sem perder qualidade" : $"Salva: {Path.GetFileName(_document.Path)}", seconds: 1.8);
        Log.Info($"Editor: salva em {_document.Path}{(lossless ? " (só a orientação)" : "")}");
    }

    private static int? JpegOrientation(string? path, BitmapMetadata? metadata) =>
        path is not null && ImageFiles.IsJpeg(path) ? ImageFiles.Orientation(metadata) : null;

    /// <summary>
    /// Foto JPEG que só foi girada ou espelhada: em vez de recodificar (o que perde um pouco de
    /// qualidade a cada vez), o mesmo arquivo com outra marcação de orientação. Null se houve outra
    /// edição ou se o arquivo não permite.
    /// </summary>
    private byte[]? LosslessJpeg(string path)
    {
        if (_fileOrientation is not int original || _document.Turn is not { } turn || !ImageFiles.IsJpeg(path))
            return null;
        return ImageFiles.WithOrientation(File.ReadAllBytes(path), ImageFiles.Combine(original, turn));
    }

    /// <summary>Antes de trocar de imagem ou fechar: oferece salvar as alterações. False = a pessoa desistiu.</summary>
    private bool ConfirmLeave()
    {
        CommitText();
        if (!HasUnsavedChanges)
            return !OwesFile || Save();
        var answer = DarkMessage.Ask(this, "Salvar as alterações?", "A imagem tem anotações ou mudanças que ainda não foram salvas.", null,
            MessageBoxResult.Cancel, ("Salvar", MessageBoxResult.Yes), ("Não salvar", MessageBoxResult.No), ("Cancelar", MessageBoxResult.Cancel));
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && Save());
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!ReadyToClose())
            e.Cancel = true;
    }

    /// <summary>
    /// Fechar uma captura com alterações copia a imagem editada e, no "Copiar e salvar" (o padrão desde a 2.9.0),
    /// grava no arquivo dela, em vez de perguntar, como o Esc do Shottr. Só copiar deixava no arquivo a captura sem a
    /// ocultação, e era ele que saía pelas capturas recentes. Sem arquivo ainda, só copia. Imagens abertas do PC continuam perguntando; se a cópia ou a
    /// gravação falhar, também pergunta (nada se perde calado).
    /// </summary>
    private bool ReadyToClose()
    {
        CommitText();
        if (!HasUnsavedChanges)
            return !OwesFile || Save();
        var save = CloseAction == AppSettings.CloseCopyAndSave && HasFile;
        // Saindo do Windows, a área de transferência some junto: só copiar perderia a edição, então pergunta.
        var copyOnly = !save && EndingSession;
        var (clean, cleanState, cleanMatches) = (_cleanVersion, _cleanState, _cleanMatchesFile);
        // Num GIF animado, a cópia é um arquivo temporário, e a edição não fica guardada: fechar pergunta se salva.
        if (IsCapture && !_document.IsAnimated && CloseAction != AppSettings.CloseAsk && !copyOnly && CopyImage(out _))
        {
            // Se a gravação falhar, o Save já avisou: a janela fica aberta para salvar de outro jeito, ainda
            // com "alterações não salvas" (a cópia marcava tudo como limpo, e o próximo Esc fechava calado).
            if (save && !Save())
            {
                (_cleanVersion, _cleanState, _cleanMatchesFile) = (clean, cleanState, cleanMatches);
                UpdateStatus();
                return false;
            }
            Log.Info($"Editor fechado: imagem editada copiada{(save ? $" e salva em {_document.Path}" : "")}");
            return true;
        }
        return ConfirmLeave();
    }

    private bool HasFile => _document.Path is { } path && File.Exists(path);

    /// <summary>
    /// Com "Copiar e salvar", a edição já foi usada (Ctrl+C, arrastar) mas ainda não está no arquivo da captura: antes
    /// de fechar ou trocar de imagem, grava. Uma captura só aberta e fechada, sem mudança, não é regravada.
    /// </summary>
    private bool OwesFile => CloseAction == AppSettings.CloseCopyAndSave && IsCapture && !_document.IsAnimated && HasFile
        && _document.Version != _savedVersion && _document.Version != _openedVersion;

    /// <summary>O Windows está saindo ou desligando (o App liga antes de fechar as janelas).</summary>
    internal static bool EndingSession { get; set; }

    /// <summary>Uma captura (ainda sem arquivo, ou na pasta das capturas ou na temporária), não uma imagem do PC.</summary>
    internal bool IsCapture => _document.Path is not { } path || !NeedsOverwriteConfirmation(path);

    /// <summary>Capturas saem com a qualidade das configurações; fotos do PC, com 92 (o padrão do editor).</summary>
    private int JpegQuality() => IsCapture ? CaptureOutput.JpegQuality : 92;

    // Aparência

    private void UpdateStatus()
    {
        var crop = _document.Crop;
        var full = _document.Pixels.Full;
        var parts = new List<string> { crop == full ? $"{crop.Width} × {crop.Height} px" : $"{crop.Width} × {crop.Height} px (recortada de {full.Width} × {full.Height})" };
        if (_document.Extent is var extent && extent != crop)
            parts.Add($"tela de {extent.Width} × {extent.Height} px");
        if (_document.Frame is not null)
            parts.Add($"com moldura: {_document.OutputSize.Width} × {_document.OutputSize.Height} px");
        var count = _document.Annotations.Count;
        if (count > 0)
            parts.Add(count == 1 ? "1 anotação" : $"{count} anotações");
        var path = _document.Path;
        var onDisk = path is not null && File.Exists(path);
        if (onDisk)
            parts.Add(FormatSize(new FileInfo(path!).Length));
        if (_document.Animation is { } animation)
            parts.Add($"GIF animado, {animation.Count} quadros, {Preview.FilePreview.Seconds(animation.Duration)}");
        if (HasUnsavedChanges)
            parts.Add("alterações não salvas");
        if (!_statusTimer.IsEnabled)
            StatusText.Text = string.Join("  ·  ", parts);
        ZoomText.Text = $"{_canvas.Zoom * 100:0}%";
        UndoButton.IsEnabled = _document.CanUndo;
        RedoButton.IsEnabled = _document.CanRedo;

        var (files, index) = onDisk ? Locate(path!) : ([], -1);
        PositionText.Text = index >= 0 ? $"{index + 1} de {files.Length}" : "";
        PreviousButton.IsEnabled = index > 0;
        NextButton.IsEnabled = index >= 0 && index < files.Length - 1;
        DeleteButton.IsEnabled = RevealButton.IsEnabled = CopyPathButton.IsEnabled = onDisk;
    }

    internal static string FormatSize(long bytes) => bytes < 1024 * 1024
        ? $"{Math.Max(1, bytes / 1024)} KB"
        : (bytes / 1024d / 1024).ToString("0.0", CultureInfo.GetCultureInfo("pt-BR")) + " MB";

    private void ShowStatus(string message)
    {
        _statusTimer.Stop();
        UpdateStatus();
        StatusText.Text = message;
        _statusTimer.Start();
    }

    private void UpdateTitle() =>
        Title = _document.Path is null ? $"{AppInfo.Name} — editor" : $"{Path.GetFileName(_document.Path)} — {AppInfo.Name}";

    private void SizeToImage()
    {
        // Cabe a imagem a 100% (mais as barras), até 90% da área de trabalho do monitor do cursor.
        var monitor = Displays.AtCursor();
        var s = monitor.Scale;
        // Num notebook de 1366 px a 125% (1093 DIPs) a largura mínima de 1240 passava da tela, mesmo
        // maximizada, e Copiar e Salvar ficavam de fora: o mínimo para na área de trabalho do monitor.
        MinWidth = Math.Min(MinWidth, monitor.WorkArea.Width / s);
        Width = Math.Clamp(_document.Pixels.Width / s + 70, MinWidth, Math.Max(MinWidth, monitor.WorkArea.Width / s * 0.9));
        Height = Math.Clamp(_document.Pixels.Height / s + 187, MinHeight, Math.Max(MinHeight, monitor.WorkArea.Height / s * 0.9));
    }

    /// <summary>Barra de título escura e da cor da barra de ferramentas: as duas viram uma faixa só.</summary>
    private void UseDarkTitleBar() => Ui.Theme.DarkTitleBar(this, Ui.Palette.Bar);

    private static BitmapFrame LoadIcon() => Ui.Theme.AppIcon();
}
