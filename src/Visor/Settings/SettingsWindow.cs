using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Visor.Editor;
using Visor.Infrastructure;
using Visor.Output;
using Visor.Ui;

namespace Visor.Settings;

/// <summary>O que a janela de configurações pede ao App.</summary>
/// <param name="Apply">Grava o settings.json, aplica e devolve os atalhos que o Windows recusou.</param>
/// <param name="SuspendHotkeys">Solta os atalhos enquanto uma caixa grava um novo (senão o próprio atalho dispararia).</param>
/// <param name="CanStartWithWindows">Só a cópia instalada inicia com o Windows.</param>
/// <param name="OpenFile">Abre o settings.json ou o log no Bloco de Notas.</param>
/// <param name="OpenFolder">Abre uma pasta no Explorer.</param>
internal sealed record SettingsHost(
    Func<AppSettings, IReadOnlyCollection<string>> Apply,
    Action SuspendHotkeys,
    bool CanStartWithWindows,
    Action<string> OpenFile,
    Action<string> OpenFolder);

/// <summary>
/// Configurações (bandeja → Configurações…), no estilo do Windows 11: as seções na lateral e, em cada uma, os
/// grupos de opções em cartões. Cada mudança vale na hora, sem botão de salvar. O settings.json continua existindo para quem quiser editar à mão.
/// </summary>
internal sealed class SettingsWindow : DarkDialog
{
    private static readonly (string Action, string Label)[] Actions =
    [
        ("area", "Capturar área"),
        ("fullscreen", "Capturar tela inteira"),
        ("repeatArea", "Repetir a última área"),
        ("scrollCapture", "Captura com rolagem"),
        ("recordGif", "Gravar GIF (de novo: parar)"),
        ("recordVideo", "Gravar vídeo MP4 (de novo: parar)"),
        ("ocr", "Copiar texto da tela (OCR)"),
        ("ocrTable", "Copiar tabela da tela (OCR)"),
        ("colorPicker", "Conta-gotas"),
        ("measure", "Régua"),
        ("pinArea", "Fixar área na tela"),
        ("activeWindow", "Capturar a janela da frente"),
        ("areaDelayed", "Área com atraso"),
        ("fullscreenDelayed", "Tela inteira com atraso"),
        ("paste", "Abrir a imagem copiada no editor"),
        ("editLast", "Editar a última captura"),
        ("drawToggle", "Desenhar na tela (liga e desliga o modo)"),
        ("drawClear", "Apagar o desenho na tela"),
    ];

    private static readonly (string Value, string Label)[] CloseChoices =
    [
        (AppSettings.CloseCopyAndSave, "Copiar e salvar"),
        (AppSettings.CloseCopy, "Copiar"),
        (AppSettings.CloseAsk, "Perguntar"),
    ];

    private static readonly (string Value, string Label)[] OcrLanguages = [("auto", "Automático"), ("pt", "Português"), ("en", "Inglês")];

    private static readonly (string Value, string Label)[] FileFormats = [(AppSettings.FormatPng, "PNG"), (AppSettings.FormatJpeg, "JPEG")];

    private static readonly int[] JpegQualities = [70, 80, 90, 100];

    private static readonly int[] ThumbnailSeconds = [3, 6, 10, 20];
    private static readonly int[] GifRates = [10, 15, 20, 30];
    private static readonly int[] VideoRates = [15, 30, 60];
    private static readonly int[] FadeSeconds = [0, 2, 3, 5, 10];
    private static readonly int[] DelaySeconds = [3, 5, 10];

    /// <summary>Teclas que o editor (ou quase todo programa) já usa: como atalho global, deixariam de chegar lá.</summary>
    private static readonly (string Keys, string Use, bool Everywhere)[] Taken =
    [
        ("Ctrl+C", "copiar", true), ("Ctrl+V", "colar", true), ("Ctrl+X", "recortar", true), ("Ctrl+Z", "desfazer", true),
        ("Ctrl+A", "selecionar tudo", true), ("Ctrl+S", "salvar", true), ("Ctrl+Y", "refazer", true),
        ("Ctrl+Shift+C", "copiar o texto (OCR) no editor", false), ("Ctrl+Shift+T", "copiar como tabela (OCR) no editor", false), ("Ctrl+Shift+S", "salvar como no editor", false),
        ("Ctrl+Shift+Z", "refazer no editor", false), ("Ctrl+E", "ajustes no editor", false), ("Ctrl+Shift+E", "achatar as anotações no editor", false), ("Ctrl+R", "girar no editor", false),
        ("Ctrl+Shift+R", "girar para a esquerda no editor", false), ("Ctrl+O", "abrir imagem no editor", false),
        ("Ctrl+W", "fechar o editor", false), ("Ctrl+0", "ajustar à janela no editor", false), ("Ctrl+1", "zoom 100% no editor", false),
        ("Ctrl+2", "ampliar no trecho marcado no editor", false), ("F11", "tela cheia no editor", false),
    ];

    private const string ToolNote = "Clique numa caixa e aperte uma letra ou um número. Delete apaga; Esc desiste. Vale nos editores a partir da próxima tecla."
        + " Uma tecla de ferramenta ganha das fixas do editor: 1 a 6 são as cores (quando nenhuma ferramenta usa o número), 7 a cor própria, F a moldura, I as informações.";

    private const string DefaultNote = "Clique numa caixa e aperte a combinação. Delete apaga; Esc desiste. Cada ação aceita até dois atalhos.";

    private static SettingsWindow? _open;

    private readonly AppSettings _settings;
    private readonly SettingsHost _host;
    private readonly List<(string Action, HotkeyBox Box)> _boxes = [];
    private readonly StackPanel _nav = new();
    private readonly Grid _pages = new();
    private readonly ScrollViewer _scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private StackPanel _page = null!;  // a seção que está sendo montada
    private StackPanel _group = null!; // o cartão em que as próximas linhas entram
    private readonly TextBlock _folder;
    private readonly TextBlock _hotkeyNote;
    private readonly TextBlock _toolNote;
    private readonly List<(string Tool, HotkeyBox Box)> _toolBoxes = [];
    private readonly FrameworkElement _thumbnailRow;
    private readonly FrameworkElement _qualityRow;
    private readonly TextBox _fileName;
    private readonly TextBlock _fileNamePreview;
    private readonly DispatcherTimer _fileNameTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int _lastThumbnail;
    private string? _recordedNote; // o que aconteceu com o último atalho gravado

    private SettingsWindow(AppSettings settings, SettingsHost host)
        : base($"Configurações do {AppInfo.Name}")
    {
        _settings = settings;
        _host = host;
        _lastThumbnail = settings.ThumbnailSeconds > 0 ? settings.ThumbnailSeconds : 6;
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 980;
        Height = Math.Min(780, SystemParameters.WorkArea.Height * 0.9);
        MinWidth = 800;
        MinHeight = 460;
        Icon = Theme.AppIcon();

        AddPage("Captura", '\uE722');
        AddGroup("Arquivo");
        AddRow(Row("Copiar para a área de transferência", "A imagem fica pronta para colar com Ctrl+V.",
            Switch(settings.CopyToClipboard, on => Change(s => s.CopyToClipboard = on))));
        AddRow(Row("Salvar cada captura em arquivo", "Na pasta abaixo, com o nome do modelo mais abaixo.",
            Switch(settings.SaveToFile, on => Change(s => s.SaveToFile = on))));
        _folder = new TextBlock { Text = settings.SaveFolder, Foreground = Theme.Dim, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = settings.SaveFolder };
        AddRow(Row("Pasta das capturas", _folder,
            Buttons(("Mudar…", ChangeFolder), ("Abrir", () => host.OpenFolder(_settings.SaveFolder)))));
        AddRow(Row("Separar em pastas por mês e ano",
            $"Dentro da pasta das capturas, uma pasta para cada mês, como {CaptureFolders.For("", DateTime.Now, monthly: true)}. "
            + "As capturas que já estão soltas na pasta continuam onde estão, e as capturas recentes mostram todas.",
            Switch(settings.MonthFolders, on => Change(s => s.MonthFolders = on))));
        // O modelo do nome vale depois de meio segundo sem digitar (cada mudança regrava o settings.json e os atalhos).
        _fileName = new TextBox { Style = Theme.Field, Text = settings.FileName, Width = 240, ToolTip = "Vazio volta ao padrão: " + FileNameTemplate.Default };
        _fileNamePreview = new TextBlock { Foreground = Theme.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        _fileNameTimer.Tick += (_, _) => ApplyFileName();
        _fileName.TextChanged += (_, _) =>
        {
            UpdateFileNamePreview();
            _fileNameTimer.Stop();
            _fileNameTimer.Start();
        };
        _fileName.LostKeyboardFocus += (_, _) => ApplyFileName();
        UpdateFileNamePreview();
        AddRow(Row("Nome do arquivo", _fileNamePreview, _fileName));
        AddRow(Row("Formato do arquivo",
            "PNG deixa letras e linhas nítidas. JPEG fica bem menor, bom para fotos, jogos e vídeos, mas borra um pouco o texto. Copiar sempre leva a imagem sem perda.",
            MakeChoice([.. FileFormats.Select(f => f.Label)], Math.Max(0, Array.FindIndex(FileFormats, f => f.Value == settings.CaptureFormat)),
                i =>
                {
                    Change(s => s.CaptureFormat = FileFormats[i].Value);
                    UpdateFileNamePreview(); // a extensão do exemplo
                })));
        // Só vale com JPEG; com PNG fica apagada, como o tempo da miniatura quando ela está desligada.
        _qualityRow = Row("Qualidade do JPEG", "Mais alta deixa a imagem mais nítida e o arquivo maior. 90 é um bom equilíbrio.",
            MakeChoice([.. JpegQualities.Select(q => $"{q}")], Nearest(JpegQualities, settings.JpegQuality),
                i => Change(s => s.JpegQuality = JpegQualities[i])));
        AddRow(_qualityRow);
        AddGroup("Depois da captura");
        AddRow(Row("Mostrar", "A miniatura no canto da tela, o editor direto ou nada.",
            MakeChoice(["Miniatura", "Editor", "Nada"], AfterCapture(), SetAfterCapture)));
        // A última opção ("Até usar") não some sozinha: fica até ser arrastada, aberta ou fechada.
        _thumbnailRow = Row("Tempo da miniatura na tela", "Com o mouse em cima, ela espera. \"Até usar\": só sai quando você arrasta, abre ou fecha.",
            MakeChoice([.. ThumbnailSeconds.Select(s => $"{s} s"), "Até usar"],
                settings.KeepThumbnail ? ThumbnailSeconds.Length : Nearest(ThumbnailSeconds, _lastThumbnail), i => Change(s =>
                {
                    s.KeepThumbnail = i == ThumbnailSeconds.Length;
                    if (!s.KeepThumbnail)
                    {
                        _lastThumbnail = ThumbnailSeconds[i];
                        s.ThumbnailSeconds = _lastThumbnail;
                    }
                })));
        AddRow(_thumbnailRow);
        AddGroup("Na hora de capturar");
        AddRow(Row("Espera da captura com atraso", "Dá tempo de abrir um menu antes do print.",
            MakeChoice([.. DelaySeconds.Select(s => $"{s} s")], Nearest(DelaySeconds, settings.DelaySeconds),
                i => Change(s => s.DelaySeconds = DelaySeconds[i]))));
        AddRow(Row("Tela inteira com mais de um monitor",
            "Só o monitor onde está o mouse, ou todos juntos numa imagem só. Na seleção de área, Enter também pega o monitor do mouse.",
            MakeChoice(["Monitor do mouse", "Todos os monitores"], settings.FullScreenAllMonitors ? 1 : 0,
                i => Change(s => s.FullScreenAllMonitors = i == 1))));
        AddRow(Row("Pôr o ponteiro do mouse nas capturas",
            "O ponteiro como estava na hora do atalho. Ligado ou não, a posição fica gravada: no editor, Ctrl+M (ou o botão da seta na barra de baixo) mostra e esconde, e ele move e muda de tamanho como as anotações.",
            Switch(settings.CapturePointer, on => Change(s => s.CapturePointer = on))));
        AddRow(Row("Reconhecer áreas na seleção",
            "Com o mouse parado, a seleção marca a caixa em volta dele (um botão, um campo, um cartão): o clique pega essa área, e a roda do mouse passa para as maiores, a janela e a tela. Desligado, o clique pega a janela.",
            Switch(settings.SmartSelection, on => Change(s => s.SmartSelection = on))));
        UpdateThumbnailRow();
        UpdateQualityRow();

        AddPage("Editor e texto", '\uE70F');
        AddGroup("Editor");
        var close = Array.FindIndex(CloseChoices, c => c.Value == settings.EditorClose);
        AddRow(Row("Ao fechar o editor de uma captura",
            "Com \"Copiar e salvar\", o arquivo da captura fica como você editou, com o que você escondeu. Com \"Copiar\", o arquivo continua com a captura original, "
            + "e é ela que sai ao arrastar ou copiar pelas capturas recentes. Imagens abertas do PC sempre perguntam.",
            MakeChoice([.. CloseChoices.Select(c => c.Label)], Math.Max(0, close), i => Change(s => s.EditorClose = CloseChoices[i].Value))));
        AddRow(Row("Reabrir capturas com as anotações editáveis",
            $"Ao fechar o editor, o {AppInfo.Name} guarda a imagem e as anotações das últimas {EditSessions.Keep} capturas editadas. "
            + "Abrir o arquivo de novo (capturas recentes, Ctrl+Shift+9, Explorer) traz tudo editável. Desligar apaga as guardadas.",
            Switch(settings.KeepEdits, on => Change(s => s.KeepEdits = on))));
        AddRow(Row("Suavizar o traço da caneta",
            "Tira o tremido da mão nos riscos à mão livre. Mais forte deixa o traço mais liso, mas ele segue o mouse com um pequeno atraso.",
            MakeChoice(["Desligada", "Leve", "Média", "Forte"], settings.PenSmoothing, i => Change(s => s.PenSmoothing = i))));
        AddGroup("Texto das imagens (OCR)");
        AddRow(Row("Juntar as linhas do texto copiado",
            "Parágrafos de PDF e slides saem corridos, e palavras partidas no fim da linha voltam inteiras. Listas e linhas curtas ficam como estão.",
            Switch(settings.OcrJoinLines, on => Change(s => s.OcrJoinLines = on))));
        AddRow(Row("Idioma do texto",
            "Automático lê em português e, quando o texto é inglês, lê de novo com o dicionário do inglês. Escolha um idioma se um trecho curto sair trocado.",
            MakeChoice([.. OcrLanguages.Select(l => l.Label)], Math.Max(0, Array.FindIndex(OcrLanguages, l => l.Value == settings.OcrLanguage)),
                i => Change(s => s.OcrLanguage = OcrLanguages[i].Value))));

        AddRow(Row("Procurar pelo texto das capturas",
            $"A busca das capturas recentes (Ctrl+F) acha também o que está escrito nas imagens. O {AppInfo.Name} lê as capturas da pasta em segundo plano, "
            + "com o OCR do Windows, e guarda o texto só neste PC, sem criptografia. Desligar apaga o texto guardado. Pelo nome e pela data, a busca funciona sempre.",
            Switch(settings.SearchCaptureText, on => Change(s => s.SearchCaptureText = on))));

        AddPage("Gravar a tela", '\uE714');
        AddGroup("Imagem");
        AddRow(Row("Quadros por segundo do GIF",
            "Mais quadros deixam o movimento mais liso e o arquivo maior. 15 serve para mostrar cliques e menus.",
            MakeChoice([.. GifRates.Select(r => $"{r}")], Nearest(GifRates, settings.RecordGifFps), i => Change(s => s.RecordGifFps = GifRates[i]))));
        AddRow(Row("Quadros por segundo do vídeo",
            "O vídeo sai em MP4 (H.264) e abre em qualquer celular ou navegador. 60 é para jogos e animações.",
            MakeChoice([.. VideoRates.Select(r => $"{r}")], Nearest(VideoRates, settings.RecordVideoFps), i => Change(s => s.RecordVideoFps = VideoRates[i]))));
        AddGroup("Som e ponteiro");
        AddRow(Row("Gravar o som do computador", "Só no vídeo: o que sai na caixa de som ou no fone (jogo, vídeo, chamada). No painel da gravação, o botão do alto-falante tira e devolve o som.",
            Switch(settings.RecordSound, on => Change(s => s.RecordSound = on))));
        AddRow(Row("Gravar o microfone", "Só no vídeo: a sua voz junto com o som do computador. Usa o microfone padrão do Windows, e só durante a gravação. Um fone Bluetooth perde qualidade enquanto o microfone dele está ligado.",
            Switch(settings.RecordMicrophone, on => Change(s => s.RecordMicrophone = on))));
        AddRow(Row("Mostrar o ponteiro do mouse na gravação", "Desligado, só o que está na tela, sem o ponteiro.",
            Switch(settings.RecordCursor, on => Change(s => s.RecordCursor = on))));

        AddPage("Desenhar na tela", '\uEE56');
        AddGroup(null);
        AddRow(Row("Cor do desenho",
            "O atalho \"Desenhar na tela\" (Ctrl+Shift+0) liga o modo: arraste para riscar por cima de qualquer programa. O mesmo atalho "
            + "ou o clique direito desligam, e o desenho fica na tela enquanto você usa o PC. No modo, Esc apaga tudo (de novo, sai), Ctrl+Z "
            + "desfaz o último risco e 1 a 6 trocam a cor. Aparece nos prints, nas gravações e no compartilhamento de tela.",
            ColorChoice(["Vermelho", "Amarelo", "Verde", "Azul", "Preto", "Branco"], settings.LiveDrawColor, i => Change(s => s.LiveDrawColor = i))));
        AddRow(Row("Espessura do desenho", "No modo, a roda do mouse troca. A suavização do traço é a da caneta do editor.",
            MakeChoice([.. Ink.ScreenInk.Widths.Select(w => $"{w}")], settings.LiveDrawSize, i => Change(s => s.LiveDrawSize = i))));
        AddRow(Row("Apagar sozinho (caneta laser)", "Cada risco some alguns segundos depois de pronto, como a caneta laser do PowerPoint. Bom para apresentar.",
            MakeChoice([.. FadeSeconds.Select(f => f == 0 ? "Não" : $"{f} s")], Nearest(FadeSeconds, settings.LiveDrawFade),
                i => Change(s => s.LiveDrawFade = FadeSeconds[i]))));

        AddPage("Atalhos", '\uE765');
        _page.Children.Add(BuildHotkeys());
        _hotkeyNote = new TextBlock
        {
            Text = DefaultNote,
            Foreground = Theme.Faint,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 12, 0, 0),
        };
        _page.Children.Add(_hotkeyNote);

        AddPage("Teclas do editor", '\uE92E');
        _page.Children.Add(BuildToolKeys());
        _toolNote = new TextBlock
        {
            Text = ToolNote,
            Foreground = Theme.Faint,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 12, 0, 0),
        };
        _page.Children.Add(_toolNote);
        var reset = Buttons(("Voltar às teclas de fábrica", ResetToolKeys));
        reset.Margin = new Thickness(-6, 14, 0, 0);
        _page.Children.Add(reset);

        AddPage("Sistema", '\uE770');
        AddGroup(null);
        AddRow(Row("Espaço pré-visualiza no Explorer",
            "Com um arquivo selecionado no Explorer ou na área de trabalho, Espaço mostra a imagem, o PDF ou o texto sem abrir nenhum programa; "
            + "Espaço ou Esc fecha, e as setas passam para o próximo. Renomear e digitar na busca continuam normais. "
            + "Nas capturas recentes e no converter/PDF, o Espaço vale sempre.",
            Switch(settings.ExplorerPreview, on => Change(s => s.ExplorerPreview = on))));
        var autostart = Switch(settings.StartWithWindows, on => Change(s => s.StartWithWindows = on));
        autostart.IsEnabled = host.CanStartWithWindows;
        AddRow(Row("Iniciar com o Windows",
            host.CanStartWithWindows ? $"O {AppInfo.Name} já fica na bandeja quando você entra no Windows." : "Só na versão instalada (tools\\publicar.ps1).",
            autostart));
        AddRow(Row("Arquivos do app", "As configurações em texto, para editar à mão, e o registro do que o app fez.",
            Buttons(("Configurações (JSON)", EditJson), ("Log", () => host.OpenFile(AppPaths.LogFile)))));
        var version = typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3);
        _page.Children.Add(new TextBlock
        {
            Text = $"Dados em {AppPaths.DataDir}",
            Foreground = Theme.Faint,
            FontSize = 12,
            Margin = new Thickness(2, 12, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        _scroller.Content = _pages;
        var about = new TextBlock { Text = $"{AppInfo.Name} {version}", Foreground = Theme.Faint, FontSize = 12, Margin = new Thickness(12, 0, 0, 4) };
        var sidebar = new DockPanel { Margin = new Thickness(12, 10, 12, 12) };
        DockPanel.SetDock(about, Dock.Bottom);
        sidebar.Children.Add(about);
        sidebar.Children.Add(_nav);
        var side = new Border { Width = 214, Background = Theme.Sidebar, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = sidebar };
        var layout = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        layout.Children.Add(side);
        layout.Children.Add(_scroller);
        Content = layout;
        ShowPage(0);
        Loaded += (_, _) => ShowRefused(_host.Apply(_settings));
        Closed += (_, _) =>
        {
            ApplyFileName(); // digitado logo antes de fechar
            if (_open == this)
                _open = null;
        };
    }

    /// <summary>Abre a janela (ou traz para a frente a que já está aberta).</summary>
    public static void Open(AppSettings settings, SettingsHost host)
    {
        if (_open is { } open)
        {
            if (open.WindowState == WindowState.Minimized)
                open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        _open = new SettingsWindow(settings, host);
        _open.Show();
        _open.Activate();
    }

    /// <summary>
    /// Fecha a janela aberta: o settings.json foi relido do disco ("Recarregar"), e ela ainda mexeria
    /// nas configurações antigas, regravando-as por cima das novas.
    /// </summary>
    public static void CloseIfOpen() => _open?.Close();

    /// <summary>Só para os testes (fora da tela, com um App de mentira).</summary>
    internal static SettingsWindow CreateForTest(AppSettings settings, SettingsHost host) => new(settings, host);

    /// <summary>
    /// Abre o settings.json no Bloco de Notas e fecha a janela: aberta, ela gravaria as opções dela por cima do
    /// que for editado à mão. Ao reabrir as Configurações, o arquivo é relido.
    /// </summary>
    private void EditJson()
    {
        _host.OpenFile(AppPaths.SettingsFile);
        Close();
    }

    internal IReadOnlyList<(string Action, HotkeyBox Box)> HotkeyBoxes => _boxes;

    internal string Note => _hotkeyNote.Text;

    private void Change(Action<AppSettings> change)
    {
        change(_settings);
        UpdateThumbnailRow();
        UpdateQualityRow();
        ShowRefused(_host.Apply(_settings));
    }

    private int AfterCapture() => _settings.OpenEditorAfterCapture ? 1 : _settings.ThumbnailSeconds > 0 ? 0 : 2;

    private void SetAfterCapture(int choice) => Change(s =>
    {
        s.OpenEditorAfterCapture = choice == 1;
        s.ThumbnailSeconds = choice == 2 ? 0 : _lastThumbnail;
    });

    private void UpdateThumbnailRow() => _thumbnailRow.IsEnabled = AfterCapture() == 0;

    /// <summary>O modelo digitado passa a valer (só se mudou: vazio é o padrão).</summary>
    private void ApplyFileName()
    {
        _fileNameTimer.Stop();
        var template = string.IsNullOrWhiteSpace(_fileName.Text) ? FileNameTemplate.Default : _fileName.Text.Trim();
        if (template != _settings.FileName)
            Change(s => s.FileName = template);
    }

    /// <summary>Exemplo do nome com o modelo da caixa e a lista das palavras que ele aceita.</summary>
    private void UpdateFileNamePreview()
    {
        var example = FileNameTemplate.Preview(_fileName.Text, DateTime.Now) + _settings.CaptureExtension();
        var tokens = string.Join(", ", FileNameTemplate.Tokens.Select(t => $"{t.Token} ({t.Example})"));
        _fileNamePreview.Text = $"Fica assim: {example}. Use {tokens}. Nome repetido ganha \"(2)\".";
    }

    /// <summary>Só para os testes: o exemplo que aparece embaixo do nome do arquivo.</summary>
    internal string FileNamePreview => _fileNamePreview.Text;

    /// <summary>Só para os testes: digita na caixa do nome do arquivo e confirma (como sair da caixa).</summary>
    internal void TypeFileName(string text)
    {
        _fileName.Text = text;
        ApplyFileName();
    }

    private void UpdateQualityRow() => _qualityRow.IsEnabled = _settings.CaptureFormat == AppSettings.FormatJpeg;

    private void ChangeFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Pasta das capturas",
            InitialDirectory = Directory.Exists(_settings.SaveFolder) ? _settings.SaveFolder : AppPaths.DefaultSaveFolder,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        _folder.Text = dialog.FolderName;
        _folder.ToolTip = dialog.FolderName;
        Change(s => s.SaveFolder = dialog.FolderName);
    }

    // Atalhos

    private Border BuildHotkeys()
    {
        var list = new StackPanel();
        for (var i = 0; i < Actions.Length; i++)
        {
            var (action, label) = Actions[i];
            var keys = _settings.Hotkeys.TryGetValue(action, out var found) ? found : [];
            var grid = new Grid { Margin = new Thickness(18, 7, 14, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            for (var slot = 0; slot < 2; slot++)
            {
                var box = new HotkeyBox(slot < keys.Length ? keys[slot] : null) { Margin = new Thickness(8, 0, 0, 0) };
                box.RecordingStarted += _host.SuspendHotkeys;
                box.RecordingEnded += () => ShowRefused(_host.Apply(_settings));
                box.Recorded += OnRecorded;
                Grid.SetColumn(box, slot + 1);
                grid.Children.Add(box);
                _boxes.Add((action, box));
            }
            if (i > 0)
                list.Children.Add(Divider());
            list.Children.Add(grid);
        }
        return Card(list);
    }

    private void OnRecorded(HotkeyBox recorded)
    {
        var action = _boxes.First(b => b.Box == recorded).Action;
        // O mesmo atalho em outra caixa sai de lá (um atalho, uma ação).
        string? movedFrom = null;
        foreach (var (other, box) in _boxes)
        {
            if (box != recorded && HotkeyBox.Same(box.Value, recorded.Value))
            {
                box.Clear();
                movedFrom = Actions.First(a => a.Action == other).Label;
            }
        }
        foreach (var (name, _) in Actions)
            _settings.Hotkeys[name] = [.. _boxes.Where(b => b.Action == name && b.Box.Value is not null).Select(b => b.Box.Value!)];
        var label = Actions.First(a => a.Action == action).Label;
        _recordedNote = recorded.Value is null ? "Atalho apagado."
            : movedFrom is not null && movedFrom != label ? $"{recorded.Value} saiu de \"{movedFrom}\" e agora é de \"{label}\"."
            : "Pronto. O atalho já vale.";
        // Um atalho global chega antes de qualquer programa: avisa quando ele tira uma tecla de uso comum.
        if (recorded.Value is not null && Taken.FirstOrDefault(t => HotkeyBox.Same(t.Keys, recorded.Value)) is { Keys: not null } taken)
        {
            _recordedNote += taken.Everywhere
                ? $" Atenção: {taken.Keys} serve para {taken.Use} em quase todos os programas, e eles deixam de recebê-lo."
                : $" Atenção: {taken.Keys} também serve para {taken.Use}, que deixa de funcionar.";
        }
        else if (recorded.Value is not null && TypesWithAltGr(recorded.Value))
        {
            _recordedNote += $" Atenção: no teclado ABNT2, AltGr é o mesmo que Ctrl+Alt, e {recorded.Value} pode tirar um caractere"
                + " (como / ? ° ¹ ² ³ £ ¢ ¬ §) de todos os programas.";
        }
        UpdateNote();
    }

    // Teclas das ferramentas do editor

    private Border BuildToolKeys()
    {
        var list = new StackPanel();
        for (var i = 0; i < EditorShortcuts.Tools.Length; i++)
        {
            var (id, label, _) = EditorShortcuts.Tools[i];
            var keys = _settings.ToolKeys.GetValueOrDefault(id) ?? [];
            var grid = new Grid { Margin = new Thickness(18, 7, 14, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            for (var slot = 0; slot < 2; slot++)
            {
                var box = new HotkeyBox(slot < keys.Length ? keys[slot] : null, singleKey: true) { Margin = new Thickness(8, 0, 0, 0) };
                box.Recorded += OnToolKeyRecorded;
                Grid.SetColumn(box, slot + 1);
                grid.Children.Add(box);
                _toolBoxes.Add((id, box));
            }
            if (i > 0)
                list.Children.Add(Divider());
            list.Children.Add(grid);
        }
        return Card(list);
    }

    /// <summary>As caixas das teclas das ferramentas (para os testes).</summary>
    internal IReadOnlyList<(string Tool, HotkeyBox Box)> ToolKeyBoxes => _toolBoxes;

    private void OnToolKeyRecorded(HotkeyBox recorded)
    {
        var tool = _toolBoxes.First(b => b.Box == recorded).Tool;
        // A mesma tecla em outra ferramenta sai de lá (uma tecla, uma ferramenta).
        string? movedFrom = null;
        foreach (var (other, box) in _toolBoxes)
        {
            if (box != recorded && recorded.Value is not null && box.Value == recorded.Value)
            {
                box.Clear();
                if (other != tool)
                    movedFrom = EditorShortcuts.Tools.First(t => t.Id == other).Label;
            }
        }
        SaveToolKeys();
        var label = EditorShortcuts.Tools.First(t => t.Id == tool).Label;
        _toolNote.Text = recorded.Value is null ? "Tecla apagada."
            : movedFrom is not null ? $"{recorded.Value} saiu de \"{movedFrom}\" e agora é de \"{label}\"."
            : $"Pronto: {recorded.Value} escolhe \"{label}\" no editor.";
        _toolNote.Foreground = Theme.Dim;
    }

    private void SaveToolKeys()
    {
        var keys = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, _, _) in EditorShortcuts.Tools)
            keys[id] = [.. _toolBoxes.Where(b => b.Tool == id && b.Box.Value is not null).Select(b => b.Box.Value!)];
        Change(s => s.ToolKeys = keys);
    }

    private void ResetToolKeys()
    {
        var defaults = EditorShortcuts.Defaults();
        foreach (var (id, _, _) in EditorShortcuts.Tools)
        {
            var boxes = _toolBoxes.Where(b => b.Tool == id).Select(b => b.Box).ToList();
            var keys = defaults[id];
            for (var slot = 0; slot < boxes.Count; slot++)
                boxes[slot].SetValue(slot < keys.Length ? keys[slot] : null);
        }
        SaveToolKeys();
        _toolNote.Text = "As teclas voltaram às de fábrica (1 ou V na seleção).";
        _toolNote.Foreground = Theme.Dim;
    }

    /// <summary>Ctrl+Alt (sem Shift nem Win) com letra, número ou tecla de símbolo: o AltGr de muitos teclados.</summary>
    internal static bool TypesWithAltGr(string hotkey) =>
        Hotkeys.Hotkey.TryParse(hotkey, out var parsed)
        && parsed.Modifiers == (Hotkeys.Hotkey.ModControl | Hotkeys.Hotkey.ModAlt)
        && parsed.VirtualKey is (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A) or (>= 0xBA and <= 0xC0) or (>= 0xDB and <= 0xE2);

    private void ShowRefused(IReadOnlyCollection<string> refused)
    {
        foreach (var (_, box) in _boxes)
            box.Refused = box.Value is not null && refused.Any(r => HotkeyBox.Same(r, box.Value));
        UpdateNote();
    }

    /// <summary>A nota embaixo dos atalhos: o que aconteceu com o último gravado e, junto (sem apagar), o aviso dos recusados.</summary>
    private void UpdateNote()
    {
        var refused = _boxes.Any(b => b.Box.Refused);
        var parts = new List<string>();
        if (_recordedNote is not null)
            parts.Add(_recordedNote);
        if (refused)
            parts.Add("Os atalhos com borda amarela não funcionam: outro programa (como o ShareX, no PrtSc) já usa. Troque ou apague.");
        _hotkeyNote.Text = parts.Count > 0 ? string.Join(" ", parts) : DefaultNote;
        _hotkeyNote.Foreground = refused || _recordedNote?.Contains("Atenção") == true ? Theme.Warning
            : _recordedNote is not null ? Theme.Dim : Theme.Faint;
    }

    // Peças da página

    /// <summary>Uma seção: o item na lateral e a página dela, com o título. As linhas seguintes entram nela.</summary>
    private void AddPage(string title, char glyph)
    {
        var index = _pages.Children.Count;
        _page = new StackPanel { Margin = new Thickness(32, 14, 32, 32), MaxWidth = 820, Visibility = Visibility.Collapsed };
        _page.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
        _pages.Children.Add(_page);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = glyph.ToString(),
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 15,
            Width = 28,
            Foreground = Theme.AccentText,
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
        var item = new RadioButton { Content = row, Style = Theme.NavChoice, Margin = new Thickness(0, 0, 0, 2) };
        System.Windows.Automation.AutomationProperties.SetName(item, title);
        item.Checked += (_, _) => ShowPage(index);
        _nav.Children.Add(item);
    }

    /// <summary>Mostra uma seção, do começo dela.</summary>
    internal void ShowPage(int index)
    {
        for (var i = 0; i < _pages.Children.Count; i++)
            _pages.Children[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        ((RadioButton)_nav.Children[index]).IsChecked = true;
        _scroller.ScrollToTop();
    }

    internal int PageCount => _pages.Children.Count;

    /// <summary>Só para os testes: quantas seções estão à mostra (sempre uma).</summary>
    internal int VisiblePages => _pages.Children.OfType<UIElement>().Count(p => p.IsVisible);

    /// <summary>Um cartão novo na seção, com um título em cima (ou sem, se a seção só tem um).</summary>
    private void AddGroup(string? title)
    {
        if (title is not null)
        {
            _page.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, _page.Children.Count == 1 ? 0 : 24, 0, 8),
            });
        }
        _group = new StackPanel();
        _page.Children.Add(Card(_group));
    }

    /// <summary>Mais uma linha no cartão, separada da anterior por um traço.</summary>
    private void AddRow(FrameworkElement row)
    {
        if (_group.Children.Count > 0)
            _group.Children.Add(Divider());
        _group.Children.Add(row);
    }

    private static Border Divider() => new() { Height = 1, Background = Theme.Line, Margin = new Thickness(18, 0, 18, 0) };

    private static Border Card(UIElement child) => new()
    {
        Background = Theme.Card,
        BorderBrush = Theme.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Child = child,
    };

    private static FrameworkElement Row(string title, string description, FrameworkElement control) =>
        Row(title, new TextBlock { Text = description, Foreground = Theme.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap }, control);

    private static FrameworkElement Row(string title, TextBlock description, FrameworkElement control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(24, 0, 0, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13.5 });
        description.Margin = new Thickness(0, 3, 0, 0);
        description.LineHeight = 17;
        text.Children.Add(description);
        var dock = new DockPanel { Margin = new Thickness(18, 13, 18, 14) };
        DockPanel.SetDock(control, Dock.Right);
        dock.Children.Add(control);
        dock.Children.Add(text);
        return dock;
    }

    /// <summary>Opções de cor: a bolinha no lugar do nome, que fica na dica (e para o leitor de tela).</summary>
    private static ChoicePanel ColorChoice(string[] names, int selected, Action<int> changed)
    {
        var panel = MakeChoice(names, selected, changed, names);
        for (var i = 0; i < names.Length; i++)
        {
            var option = (RadioButton)panel.Children[i];
            option.Content = new System.Windows.Shapes.Ellipse
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 2, 0, 1),
                Fill = new SolidColorBrush(EditorPalette.Swatches[i]),
                Stroke = Theme.Faint,
                StrokeThickness = 1,
            };
            System.Windows.Automation.AutomationProperties.SetName(option, names[i]);
        }
        return panel;
    }

    private static ToggleButton Switch(bool on, Action<bool> changed)
    {
        var toggle = new ToggleButton { Style = Theme.Switch, IsChecked = on };
        toggle.Checked += (_, _) => changed(true);
        toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    private static StackPanel Buttons(params (string Text, Action Click)[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, click) in buttons)
        {
            var button = MakeButton(text, click, accent: false);
            button.Margin = new Thickness(6, 0, 0, 0);
            panel.Children.Add(button);
        }
        return panel;
    }

    private static int Nearest(int[] options, int value) =>
        Array.IndexOf(options, options.MinBy(o => Math.Abs(o - value)));
}
