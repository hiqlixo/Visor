using System.Globalization;
using System.Windows;
using System.Windows.Controls;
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
using Visor.Preview;
using Visor.Tray;
using Visor.Ui;

namespace Visor.Output;

/// <summary>
/// Capturas recentes (clique esquerdo no ícone da bandeja, como no ShareX): as imagens e os vídeos mais novos da
/// pasta das capturas em miniaturas, agrupados por dia, com um selo nos GIFs e nos vídeos (e a duração deles).
/// Clique abre no editor (o vídeo, no programa padrão do Windows); arrastar solta o arquivo
/// em outro app; o clique direito copia, fixa na tela, mostra no Explorer ou manda para a Lixeira. A
/// lista se atualiza sozinha quando uma captura nova entra na pasta. À esquerda ficam as funções do
/// menu da bandeja, também como no ShareX. O campo de busca procura na pasta inteira, pelo nome, pela data e, com
/// a opção ligada, pelo texto das imagens (<see cref="CaptureTextIndex"/>).
/// </summary>
internal sealed class RecentWindow : DarkDialog
{
    private const int Limit = 60;          // as mais novas; o resto fica no Explorer
    private const int SearchLimit = 200;   // na busca, que olha a pasta inteira
    private const int ThumbPixels = 360;   // lado maior da miniatura decodificada (nítida também a 150%)
    private const double TileWidth = 176;
    private const double SidebarWidth = 300;
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private const double PictureHeight = 118;
    private static readonly Brush BadgeBrush = Frozen(Color.FromArgb(0xD9, Palette.Well.R, Palette.Well.G, Palette.Well.B));
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons");

    private static RecentWindow? _open;

    private const string DefaultNote = "Clique abre no editor (vídeos, no player) · Espaço pré-visualiza · arraste para soltar em outro app · botão direito: copiar, fixar, Lixeira";

    private readonly string _folder;
    private readonly bool _nearTray;
    private readonly StackPanel _days = new();
    private readonly TextBlock _summary;
    private readonly TextBlock _note;
    private readonly TextBlock _empty;
    private readonly TextBlock _emptyIcon;
    private readonly StackPanel _emptyPanel;
    private readonly ContextMenu _menu;
    private readonly FileSystemWatcher? _watcher;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _noteTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<string, (DateTime Modified, Peeked Info)> _thumbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _files = [];
    private readonly Dictionary<string, (Image Picture, TextBlock Size, TextBlock Badge)> _tiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBox _search;
    private readonly TextBlock _searchPrompt;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private int _unread; // capturas cujo texto ainda não foi lido
    private int _ticket;
    private int _pending; // miniaturas ainda decodificando
    private string? _menuPath;
    private Point? _pressedAt;
    private string? _pressedPath;
    private string? _hoverPath; // o Espaço pré-visualiza a captura sob o mouse
    private bool _closed;

    private RecentWindow(string folder, bool nearTray)
        : base($"Capturas recentes — {AppInfo.Name}")
    {
        _folder = folder;
        _nearTray = nearTray;
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = SidebarWidth + 4 * (TileWidth + 10) + 60;
        Height = 640; // a lateral inteira cabe sem rolar
        MinWidth = SidebarWidth + 3 * (TileWidth + 10) + 60;
        MinHeight = 320;
        Icon = Theme.AppIcon();

        var header = new DockPanel { Margin = new Thickness(24, 14, 24, 10) };
        var folderButton = MakeButton("Abrir a pasta", () => CaptureOutput.OpenFolder(_folder), accent: false);
        folderButton.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(folderButton, Dock.Right);
        header.Children.Add(folderButton);
        Button? clearButton = null;
        clearButton = MakeButton("Limpar", () => OpenClearMenu(clearButton!), accent: false);
        clearButton.VerticalAlignment = VerticalAlignment.Center;
        clearButton.Margin = new Thickness(0, 0, 8, 0);
        clearButton.ToolTip = "Limpar a lista (os arquivos continuam na pasta) ou mandar as capturas da lista para a Lixeira";
        DockPanel.SetDock(clearButton, Dock.Right);
        header.Children.Add(clearButton);
        // A lista de uma busca não é "a lista": limpar ou mandar tudo para a Lixeira no meio dela enganaria.
        // O campo aplica a folga duas vezes (o modelo e o próprio TextBox): 14 deixa o texto digitado onde estava o "Procurar".
        _search = new TextBox { Style = Theme.Field, Width = 210, Padding = new Thickness(14, 3, 5, 3), ToolTip = "Procura na pasta inteira, pelo nome, pela data (21/12, dezembro) e pelo texto das imagens, se a opção estiver ligada (Ctrl+F)" };
        _searchPrompt = new TextBlock { Text = "Procurar", Foreground = Theme.Dim, FontSize = 12.5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(31, 0, 0, 0) };
        var searchBox = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        searchBox.Children.Add(_search);
        searchBox.Children.Add(_searchPrompt);
        searchBox.Children.Add(new TextBlock
        {
            Text = "\uE721",
            FontFamily = IconFont,
            FontSize = 13,
            Foreground = Theme.Faint,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        });
        DockPanel.SetDock(searchBox, Dock.Right);
        header.Children.Add(searchBox);
        _searchTimer.Tick += (_, _) => Search();
        _search.TextChanged += (_, _) =>
        {
            _searchPrompt.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clearButton.IsEnabled = CaptureSearch.Terms(_search.Text).Length == 0;
            _searchTimer.Stop();
            _searchTimer.Start();
        };
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = "Capturas recentes", FontSize = 20, FontWeight = FontWeights.SemiBold });
        _summary = new TextBlock { Foreground = Theme.Dim, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 12, 0) };
        titles.Children.Add(_summary);
        header.Children.Add(titles);

        _note = new TextBlock { Foreground = Theme.Faint, FontSize = 12, Margin = new Thickness(24, 8, 24, 12), TextTrimming = TextTrimming.CharacterEllipsis };
        _empty = new TextBlock
        {
            Text = "Nenhuma captura ainda. Ctrl+Shift+2 captura uma área; ela aparece aqui.",
            Foreground = Theme.Dim,
            FontSize = 13.5,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 460,
        };
        _emptyIcon = new TextBlock { FontFamily = IconFont, FontSize = 34, Foreground = Theme.Faint, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        _emptyPanel = new StackPanel { Margin = new Thickness(0, 120, 10, 0), Visibility = Visibility.Collapsed };
        _emptyPanel.Children.Add(_emptyIcon);
        _emptyPanel.Children.Add(_empty);
        var body = new StackPanel { Margin = new Thickness(24, 0, 14, 8) };
        body.Children.Add(_emptyPanel);
        body.Children.Add(_days);

        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_note, Dock.Bottom);
        dock.Children.Add(header);
        dock.Children.Add(_note);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body });
        var layout = new DockPanel();
        var sidebar = BuildSidebar();
        DockPanel.SetDock(sidebar, Dock.Left);
        layout.Children.Add(sidebar);
        layout.Children.Add(dock);
        Content = layout;

        _menu = BuildMenu();
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            Refresh();
        };
        _noteTimer.Tick += (_, _) =>
        {
            _noteTimer.Stop();
            _note.Text = DefaultNote;
        };
        _note.Text = DefaultNote;
        try
        {
            // Antes da 1ª captura a pasta ainda não existe: sem ela, não havia quem avisar, e a captura
            // tirada com a janela aberta nunca aparecia.
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error($"Não consegui criar {folder}", ex);
        }
        if (Directory.Exists(folder))
        {
            // Captura nova, salva pelo editor ou apagada: a lista acompanha (com uma folga, porque o arquivo
            // ainda está sendo gravado quando o primeiro aviso chega).
            // As pastas dos meses entram junto, inclusive a que ainda vai ser criada na virada do mês.
            _watcher = new FileSystemWatcher(folder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                IncludeSubdirectories = true,
            };
            void Changed(object? sender, EventArgs e)
            {
                if (e is FileSystemEventArgs change && !CaptureFolders.Affects(folder, change.FullPath)
                    && !(e is RenamedEventArgs renamed && CaptureFolders.Affects(folder, renamed.OldFullPath)))
                    return;
                Dispatcher.BeginInvoke(() =>
                {
                    _refresh.Stop();
                    _refresh.Start();
                });
            }
            _watcher.Created += Changed;
            _watcher.Changed += Changed;
            _watcher.Deleted += Changed;
            _watcher.Renamed += Changed;
            _watcher.Error += Changed; // muitos arquivos de uma vez estouram o buffer: relê tudo
            _watcher.EnableRaisingEvents = true;
        }

        if (nearTray)
        {
            // Perto do relógio, como os painéis da bandeja do Windows; entra com um esmaecer curto.
            Opacity = 0;
            SourceInitialized += (_, _) => PlaceNearTray();
            Loaded += (_, _) => BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        }
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (_search.Text.Length > 0)
                {
                    _search.Clear(); // o primeiro Esc volta para a lista; o segundo fecha
                    Search();
                }
                else
                {
                    Close();
                }
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                _search.Focus();
                _search.SelectAll();
            }
            else if (e.Key == Key.F5)
            {
                e.Handled = true;
                Refresh();
            }
            else if (_search.IsKeyboardFocused && !Preview.PreviewWindow.IsOpenFor(this))
            {
                // Digitando: o espaço e as setas são do campo.
            }
            else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && (_hoverPath is not null || Preview.PreviewWindow.IsOpenFor(this)))
            {
                e.Handled = true;
                PreviewSpace();
            }
            else if (e.Key is Key.Left or Key.Right && Keyboard.Modifiers == ModifierKeys.None
                && Preview.PreviewWindow.IsOpenFor(this) && Preview.PreviewWindow.CurrentPath is { } current)
            {
                e.Handled = true;
                if (Neighbor(current, e.Key == Key.Left ? -1 : 1) is { } other)
                    Preview.PreviewWindow.Follow(other, this);
            }
        };
        Closed += (_, _) =>
        {
            _closed = true;
            CaptureTextIndex.Progress -= OnTextProgress;
            _searchTimer.Stop();
            _refresh.Stop();
            _noteTimer.Stop();
            _watcher?.Dispose();
            Preview.PreviewWindow.CloseFor(this);
            if (_open == this)
                _open = null;
        };
        CaptureTextIndex.Progress += OnTextProgress;
        Refresh();
    }

    /// <summary>Abre a janela (ou traz para a frente a que já está aberta), com as capturas de <paramref name="folder"/>.</summary>
    public static void Open(string folder)
    {
        if (_open is { } open && string.Equals(open._folder, folder, StringComparison.OrdinalIgnoreCase))
        {
            if (!open.IsVisible)
                open.Show(); // escondida durante uma captura pedida pela lateral
            if (open.WindowState == WindowState.Minimized)
                open.WindowState = WindowState.Normal;
            open.Refresh();
            BringToFront(open);
            return;
        }
        _open?.Close();
        _open = new RecentWindow(folder, nearTray: true);
        _open.Show();
        BringToFront(_open);
    }

    /// <summary>Só para os testes (fora da tela, numa pasta de mentira).</summary>
    internal static RecentWindow CreateForTest(string folder) => new(folder, nearTray: false);

    /// <summary>"Abrir no editor"; os testes trocam (para não abrir o editor na tela).</summary>
    internal static Action<string> OpenInEditor { get; set; } = EditorWindow.OpenFile;

    /// <summary>Clique num vídeo: o programa padrão do Windows (o editor é de imagens). Os testes trocam.</summary>
    internal static Action<string> OpenVideo { get; set; } = path =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });

    /// <summary>"Copiar arquivo" (o GIF continua animado ao colar no WhatsApp ou no Discord); os testes trocam.</summary>
    internal static Action<IReadOnlyList<string>> SetClipboardFiles { get; set; } = NativeClipboard.SetFiles;

    /// <summary>
    /// Quando a lista foi limpa: só aparecem as imagens gravadas depois disso (os arquivos continuam na
    /// pasta). Null = todas. O App guarda no state.json.
    /// </summary>
    public static DateTime? ClearedAt { get; set; }

    public static Action<DateTime?>? ClearedAtChanged { get; set; }

    /// <summary>Roda uma função da lateral e termina quando ela termina (a captura inteira). O App põe; os testes trocam.</summary>
    internal static Func<string, Task>? RunCommand { get; set; }

    /// <summary>Os atalhos de uma ação como o menu da bandeja mostra ("PrtSc, Ctrl+Shift+2"). O App põe.</summary>
    internal static Func<string, string?> Shortcut { get; set; } = _ => null;

    /// <summary>A espera das capturas com atraso, para o nome delas ("Área em 3 s").</summary>
    internal static int DelaySeconds { get; set; } = 3;

    /// <summary>O que está no campo de busca.</summary>
    internal string Query
    {
        get => _search.Text;
        set
        {
            _search.Text = value;
            Search();
        }
    }

    internal string Summary => _summary.Text;

    internal string EmptyText => _empty.Text;

    private void Search()
    {
        _searchTimer.Stop();
        Refresh();
    }

    /// <summary>O texto das capturas está sendo lido (de uma thread de trabalho).</summary>
    private void OnTextProgress(int left) => Dispatcher.BeginInvoke(() =>
    {
        _unread = left;
        // Com uma busca aberta, as que acabaram de ser lidas entram no resultado aos poucos.
        if (!_closed && _search.Text.Length > 0 && (left == 0 || left % 20 == 0))
            Fill(readText: false);
    });

    /// <summary>As imagens mostradas, da mais nova para a mais velha.</summary>
    internal IReadOnlyList<string> Files => _files;

    /// <summary>Os títulos dos dias, na ordem ("Hoje", "Ontem", "sábado, 1 de novembro").</summary>
    internal IEnumerable<string> DayTitles => _days.Children.OfType<TextBlock>().Select(t => t.Text);

    /// <summary>Todas as miniaturas já foram decodificadas.</summary>
    internal bool ThumbnailsReady => _pending == 0;

    internal string Note => _note.Text;

    private static void BringToFront(Window window)
    {
        // Pelo clique na bandeja o Windows costuma deixar trazer para a frente; se recusar, "sempre no topo" por um instante resolve.
        if (!window.Activate())
        {
            window.Topmost = true;
            window.Topmost = false;
        }
    }

    private void PlaceNearTray()
    {
        var monitor = Displays.AtCursor();
        var s = monitor.Scale;
        // 1104 DIPs a 200% num monitor de 1080p passam da tela: a largura também para na área de trabalho.
        var width = (int)Math.Round(Math.Min(Width, monitor.WorkArea.Width / s - 24) * s);
        if (width < (int)Math.Round(Width * s))
            Width = width / s;
        var height = (int)Math.Round(Math.Min(Height, monitor.WorkArea.Height / s - 24) * s);
        if (height < (int)Math.Round(Height * s))
            Height = height / s;
        var gap = (int)Math.Round(12 * s);
        NativeWindow.MoveTo(new WindowInteropHelper(this).Handle, monitor.WorkArea.Right - width - gap, monitor.WorkArea.Bottom - height - gap);
    }

    // As funções à esquerda: as mesmas do menu da bandeja

    /// <summary>A lateral: capturas, ferramentas e imagens, nos grupos do menu da bandeja, e as configurações embaixo.</summary>
    private Border BuildSidebar()
    {
        var list = new StackPanel { Margin = new Thickness(10, 8, 10, 8) };
        void Heading(string text) => list.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = Theme.Faint,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, list.Children.Count == 0 ? 6 : 16, 0, 5),
        });
        Heading("Capturar");
        foreach (var command in MenuCommands.Captures)
            list.Children.Add(SideButton(command, command.Label, command.Glyph));
        foreach (var command in MenuCommands.Delayed)
            list.Children.Add(SideButton(command, MenuCommands.DelayedLabel(command, DelaySeconds), MenuCommands.DelayedGlyph));
        Heading("Ferramentas");
        foreach (var command in MenuCommands.Tools)
            list.Children.Add(SideButton(command, command.Label, command.Glyph));
        Heading("Imagens");
        foreach (var command in MenuCommands.Images)
            list.Children.Add(SideButton(command, command.Label, command.Glyph));

        var settings = SideButton(MenuCommands.Settings, MenuCommands.Settings.Label, MenuCommands.Settings.Glyph);
        settings.Margin = new Thickness(10, 6, 10, 8);
        // A linha separa as Configurações da lista que rola por trás dela numa janela baixa.
        var footer = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = settings };
        var panel = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = list });
        return new Border
        {
            Width = SidebarWidth,
            Background = Theme.Sidebar,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = panel,
        };
    }

    /// <summary>Uma função da lateral: o ícone, o nome e, à direita, os atalhos dela.</summary>
    private Button SideButton(MenuCommand command, string label, char glyph)
    {
        var row = new DockPanel();
        var icon = new TextBlock { Text = glyph.ToString(), FontFamily = IconFont, FontSize = 15, Width = 28, Foreground = Theme.AccentText, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (Shortcut(command.Command) is { } keys)
        {
            var shortcut = new TextBlock { Text = keys, Foreground = Theme.Faint, FontSize = 11.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(shortcut, Dock.Right);
            row.Children.Add(shortcut);
        }
        row.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row,
            Style = Theme.NavItem,
            Padding = new Thickness(10, 5, 10, 5),
            Tag = command.Command,
        };
        button.Click += (_, _) => RunFromSidebar(command);
        return button;
    }

    /// <summary>
    /// Uma função da lateral. Nas capturas, como no ShareX: a janela sai da tela antes de a imagem congelar
    /// (senão entraria na captura) e volta quando a captura termina.
    /// </summary>
    internal async void RunFromSidebar(MenuCommand command)
    {
        if (RunCommand is not { } run)
            return;
        try
        {
            if (!command.Capture)
            {
                await run(command.Command);
                return;
            }
            Preview.PreviewWindow.CloseFor(this); // é sempre visível e entraria na captura
            Hide();
            try
            {
                await Task.Delay(250);
                await run(command.Command);
            }
            finally
            {
                if (!_closed)
                    ShowAgain();
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao rodar {command.Command} pela janela das recentes", ex);
        }
    }

    /// <summary>
    /// Volta depois de uma captura. Se ela abriu uma janela do Visor (o editor, uma imagem fixada), fica logo
    /// atrás dela; senão, vem para a frente. A dos testes (fora da tela) nunca toma o foco.
    /// </summary>
    private void ShowAgain()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(foreground, out var process);
        var ours = process == (uint)Environment.ProcessId;
        if (!_nearTray || ours)
        {
            var activated = ShowActivated;
            ShowActivated = false;
            Show();
            ShowActivated = activated;
            // Logo atrás de uma janela "sempre visível" (a imagem fixada na tela), o Windows deixaria esta também
            // sempre visível, para sempre (o Topmost do WPF continua false e nada desfaz): aí só aparece, sem ir atrás.
            var topmost = (NativeMethods.GetWindowLongPtr(foreground, NativeMethods.GwlExStyle) & NativeMethods.WsExTopmost) != 0;
            if (ours && !topmost)
                NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, foreground, 0, 0, 0, 0,
                    NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        }
        else
        {
            Show();
            BringToFront(this);
        }
        Refresh();
    }

    /// <summary>Relê a pasta e refaz a lista; miniaturas já decodificadas (do mesmo arquivo e data) são reaproveitadas.</summary>
    internal void Refresh() => Fill(readText: true);

    /// <param name="readText">Manda ler o texto das capturas novas (com a busca pelo texto ligada).</param>
    private void Fill(bool readText)
    {
        if (_closed)
            return;
        var index = CaptureTextIndex.Current;
        if (readText)
            index?.Update(_folder);
        var terms = CaptureSearch.Terms(_search.Text);
        var searching = terms.Length > 0;
        var limit = searching ? SearchLimit : Limit;
        var found = 0;
        var ticket = ++_ticket;
        FileInfo[] files;
        // A busca olha a pasta inteira, também o que foi tirado da lista.
        var since = searching ? null : ClearedAt;
        try
        {
            var all = CaptureFolders.Files(_folder)
                .Where(f => (ImageFiles.IsImage(f.FullName) || VideoFiles.IsVideo(f.FullName)) && (since is null || f.LastWriteTime > since)
                    && (!searching || CaptureSearch.Matches(terms, Path.GetFileNameWithoutExtension(f.Name), f.LastWriteTime, index?.TextOf(f))))
                .OrderByDescending(f => f.LastWriteTime).ToList();
            found = all.Count;
            files = [.. all.Take(limit)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Não consegui ler {_folder}", ex);
            files = [];
        }

        _files.Clear();
        _files.AddRange(files.Select(f => f.FullName));
        // As miniaturas de quem saiu da lista (apagada, limpa, além das 60) não ficam na memória enquanto a janela vive.
        foreach (var gone in _thumbs.Keys.Where(k => !_files.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
            _thumbs.Remove(gone);
        _tiles.Clear();
        _days.Children.Clear();
        _emptyPanel.Visibility = files.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _emptyIcon.Text = searching ? "\uE721" : "\uE91B";
        _empty.Text = searching
            ? $"Nada com \u201C{_search.Text.Trim()}\u201D " + (index is null
                ? "no nome nem na data. Para achar também pelo que está escrito nas imagens, ligue \u201CProcurar pelo texto das capturas\u201D nas configurações."
                : _unread > 0 ? $"até agora: falta ler o texto de {_unread} capturas." : "no nome, na data nem no texto das capturas.")
            : since is null
            ? "Nenhuma captura ainda. Ctrl+Shift+2 captura uma área; ela aparece aqui."
            : "Nada novo desde que a lista foi limpa. As próximas capturas aparecem aqui; as antigas continuam na pasta (Limpar → Mostrar todas de novo).";
        var cleared = since is not { } when ? ""
            : when.Date == DateTime.Today ? $" · lista limpa hoje às {when:HH:mm}"
            : $" · lista limpa em {when.ToString("d/M", Portuguese)} às {when:HH:mm}";
        _summary.Text = searching
            ? (found == 1 ? "1 encontrada" : $"{found} encontradas") + (found > files.Length ? $", as {files.Length} mais novas aqui" : "")
                + (index is not null && _unread > 0 ? $" · lendo o texto das capturas, faltam {_unread}" : "")
            : (files.Length == 0 ? _folder
            : files.Length == Limit ? $"As {Limit} mais novas de {_folder}"
            : $"{(files.Length == 1 ? "1 captura" : $"{files.Length} capturas")} em {_folder}") + cleared;

        WrapPanel? row = null;
        DateTime? day = null;
        var missing = new List<(string Path, DateTime Modified)>();
        foreach (var file in files)
        {
            if (file.LastWriteTime.Date != day)
            {
                day = file.LastWriteTime.Date;
                _days.Children.Add(new TextBlock
                {
                    Text = DayTitle(day.Value),
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, _days.Children.Count == 0 ? 6 : 16, 0, 10),
                });
                row = new WrapPanel();
                _days.Children.Add(row);
            }
            row!.Children.Add(Tile(file, searching ? CaptureSearch.Excerpt(terms, index?.TextOf(file)) : null));
            if (!_thumbs.TryGetValue(file.FullName, out var cached) || cached.Modified != file.LastWriteTimeUtc)
                missing.Add((file.FullName, file.LastWriteTimeUtc));
        }
        LoadThumbnails(missing, ticket);
    }

    private static string DayTitle(DateTime day)
    {
        var today = DateTime.Today;
        if (day == today)
            return "Hoje";
        if (day == today.AddDays(-1))
            return "Ontem";
        return day.ToString(day.Year == today.Year ? "dddd, d 'de' MMMM" : "d 'de' MMMM 'de' yyyy", Portuguese);
    }

    /// <param name="excerpt">Na busca, o pedaço do texto da captura onde a palavra foi achada.</param>
    private Border Tile(FileInfo file, string? excerpt)
    {
        var path = file.FullName;
        var picture = new Image { HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var size = new TextBlock { Foreground = Theme.Faint, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        // O selo de GIF ou vídeo aparece já pela extensão; a duração chega com a miniatura.
        var badgeText = new TextBlock { Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold };
        var badge = new Border
        {
            Background = BadgeBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1, 6, 2),
            Margin = new Thickness(8, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
            Child = badgeText,
        };
        var kind = KindOf(path);
        badge.Visibility = kind == MediaKind.Still ? Visibility.Collapsed : Visibility.Visible;
        if (_thumbs.TryGetValue(path, out var cached))
        {
            ShowPicture(picture, cached.Info.Thumb);
            size.Text = cached.Info.Width > 0 ? $"{cached.Info.Width} × {cached.Info.Height}" : "";
        }
        ShowBadge(badgeText, kind, cached.Info?.Length);
        _tiles[path] = (picture, size, badgeText);

        var caption = new DockPanel { Margin = new Thickness(10, 0, 10, 1), Height = 30 };
        DockPanel.SetDock(size, Dock.Right);
        caption.Children.Add(size);
        caption.Children.Add(new TextBlock { Text = file.LastWriteTime.ToString("HH:mm", Portuguese), FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(PictureHeight) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // A imagem vai até a borda do cartão, com os dois cantos de cima arredondados junto com ele.
        grid.Children.Add(new Grid
        {
            Background = Theme.Well,
            Clip = new RectangleGeometry(new Rect(0, 0, TileWidth - 2, PictureHeight + 20), 9, 9),
            Children = { picture },
        });
        grid.Children.Add(badge);
        Grid.SetRow(caption, 1);
        grid.Children.Add(caption);

        var tile = new Border
        {
            Width = TileWidth,
            Background = Theme.Card,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 10, 10),
            Cursor = Cursors.Hand,
            Child = grid,
            ToolTip = $"{file.Name}\n{file.LastWriteTime.ToString("d 'de' MMMM, HH:mm:ss", Portuguese)} · {EditorWindow.FormatSize(file.Length)}"
                + (kind == MediaKind.Video ? "\nClique abre no programa de vídeo do Windows" : "")
                + (excerpt is null ? "" : $"\n{excerpt}"),
        };
        tile.MouseEnter += (_, _) =>
        {
            tile.Background = Theme.Control;
            tile.BorderBrush = Theme.AccentText;
            _hoverPath = path;
        };
        tile.MouseLeave += (_, _) =>
        {
            tile.Background = Theme.Card;
            tile.BorderBrush = Theme.Line;
            if (_hoverPath == path)
                _hoverPath = null;
        };
        tile.MouseLeftButtonDown += (_, e) =>
        {
            _pressedAt = e.GetPosition(this);
            _pressedPath = path;
            tile.CaptureMouse();
            e.Handled = true;
        };
        tile.MouseMove += (_, e) =>
        {
            if (_pressedAt is not { } start || _pressedPath != path || e.LeftButton != MouseButtonState.Pressed)
                return;
            var moved = e.GetPosition(this) - start;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            _pressedAt = null;
            tile.ReleaseMouseCapture();
            // Só cópia: "mover" deixaria o Explorer tirar o arquivo da pasta das capturas.
            DragDrop.DoDragDrop(tile, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (_pressedAt is null || _pressedPath != path)
                return;
            _pressedAt = null;
            tile.ReleaseMouseCapture();
            e.Handled = true;
            OpenFile(path);
        };
        tile.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _menuPath = path;
            _menu.PlacementTarget = tile;
            _menu.IsOpen = true;
        };
        return tile;
    }

    /// <summary>
    /// Põe a imagem na miniatura. As de proporção parecida com a do quadro o enchem (perdem um pouco das beiradas);
    /// as muito largas, muito altas ou menores que ele aparecem inteiras, com o fundo em volta.
    /// </summary>
    private static void ShowPicture(Image picture, BitmapSource? thumb)
    {
        picture.Source = thumb;
        if (thumb is null)
            return;
        var ratio = (double)thumb.PixelWidth / thumb.PixelHeight;
        var fills = ratio is > 1.15 and < 2 && thumb.PixelWidth >= TileWidth && thumb.PixelHeight >= PictureHeight;
        picture.Stretch = fills ? Stretch.UniformToFill : Stretch.Uniform;
        picture.StretchDirection = fills ? StretchDirection.Both : StretchDirection.DownOnly;
        // O que sobra sai da direita e de baixo: o começo das linhas e o título da janela ficam à vista.
        picture.HorizontalAlignment = fills ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        picture.VerticalAlignment = fills ? VerticalAlignment.Top : VerticalAlignment.Center;
        picture.Margin = new Thickness(fills ? 0 : 8);
    }

    /// <summary>
    /// Espaço: pré-visualiza a captura sob o mouse (Espaço de novo fecha). Com a janela aberta e o mouse fora das
    /// miniaturas, fecha. ← e → passam para a vizinha.
    /// </summary>
    internal void PreviewSpace()
    {
        if (_hoverPath is { } path && _files.Contains(path))
            Preview.PreviewWindow.Toggle(path, this, Neighbor);
        else
            Preview.PreviewWindow.CloseFor(this);
    }

    /// <summary>A captura <paramref name="delta"/> posições depois de <paramref name="path"/> na lista (a mais nova primeiro).</summary>
    internal string? Neighbor(string path, int delta)
    {
        var index = _files.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        var next = index + delta;
        return index < 0 || next < 0 || next >= _files.Count ? null : _files[next];
    }

    internal string? HoverPath
    {
        get => _hoverPath;
        set => _hoverPath = value;
    }

    /// <summary>
    /// Decodifica as miniaturas que faltam, uma por vez, fora da thread da interface. A thread é STA: a miniatura dos
    /// vídeos vem do Explorer (COM do Shell).
    /// </summary>
    private void LoadThumbnails(List<(string Path, DateTime Modified)> missing, int ticket)
    {
        _pending = missing.Count;
        if (missing.Count == 0)
            return;
        var thread = new Thread(() =>
        {
            foreach (var (path, modified) in missing)
            {
                if (_closed || ticket != _ticket)
                    return;
                var info = Peek(path);
                Dispatcher.BeginInvoke(() =>
                {
                    if (ticket != _ticket)
                        return;
                    _thumbs[path] = (modified, info);
                    if (_tiles.TryGetValue(path, out var tile))
                    {
                        ShowPicture(tile.Picture, info.Thumb);
                        tile.Size.Text = info.Width > 0 ? $"{info.Width} × {info.Height}" : "";
                        ShowBadge(tile.Badge, KindOf(path), info.Length);
                    }
                    _pending--;
                });
            }
        }) { IsBackground = true, Name = "Miniaturas das recentes" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>O que a miniatura mostra: a imagem pequena, o tamanho e, de um GIF animado ou de um vídeo, a duração.</summary>
    internal sealed record Peeked(BitmapSource? Thumb, int Width, int Height, TimeSpan? Length);

    internal enum MediaKind
    {
        Still,
        Gif,
        Video,
    }

    internal static MediaKind KindOf(string path) =>
        VideoFiles.IsVideo(path) ? MediaKind.Video : VideoFiles.IsGif(path) ? MediaKind.Gif : MediaKind.Still;

    /// <summary>"GIF · 3,2 s" (só "GIF" se é parado) e "▶ 0:12" nos vídeos.</summary>
    private static void ShowBadge(TextBlock badge, MediaKind kind, TimeSpan? length)
    {
        badge.Inlines.Clear();
        if (kind == MediaKind.Gif)
        {
            badge.Inlines.Add(new System.Windows.Documents.Run("GIF"));
            if (length is { } gif)
                badge.Inlines.Add(new System.Windows.Documents.Run($" · {Preview.FilePreview.Seconds(gif)}") { FontWeight = FontWeights.Normal });
        }
        else if (kind == MediaKind.Video)
        {
            badge.Inlines.Add(new System.Windows.Documents.Run("\uE768") { FontFamily = IconFont, FontSize = 9.5, BaselineAlignment = BaselineAlignment.Center });
            badge.Inlines.Add(new System.Windows.Documents.Run(length is { } video ? $" {VideoFiles.Clock(video)}" : " Vídeo"));
        }
    }

    /// <summary>A miniatura e o que vai no selo. Precisa rodar numa thread STA (a miniatura dos vídeos).</summary>
    internal static Peeked Peek(string path)
    {
        if (VideoFiles.IsVideo(path))
        {
            var thumb = ShellInterop.Thumbnail(path, ThumbPixels);
            // As propriedades do vídeo são assíncronas (WinRT): esperadas numa thread do pool, não nesta STA.
            var info = Task.Run(() => VideoFiles.InfoAsync(path)).GetAwaiter().GetResult();
            return new Peeked(thumb, info?.Width ?? 0, info?.Height ?? 0, info?.Duration);
        }
        var (picture, width, height) = Decode(path);
        var length = VideoFiles.IsGif(path) && VideoFiles.GifLength(path) is { Frames: > 1 } gif ? gif.Duration : (TimeSpan?)null;
        return new Peeked(picture, width, height, length);
    }

    private static (BitmapSource? Thumb, int Width, int Height) Decode(string path)
    {
        try
        {
            // Compartilhado: o arquivo pode estar sendo gravado (captura nova) ou apagado ao mesmo tempo.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            int width = frame.PixelWidth, height = frame.PixelHeight;
            stream.Position = 0;
            var thumb = new BitmapImage();
            thumb.BeginInit();
            thumb.StreamSource = stream;
            thumb.CacheOption = BitmapCacheOption.OnLoad;
            thumb.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width >= height)
                thumb.DecodePixelWidth = Math.Min(width, ThumbPixels);
            else
                thumb.DecodePixelHeight = Math.Min(height, ThumbPixels);
            thumb.EndInit();
            thumb.Freeze();
            return (thumb, width, height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return (null, 0, 0); // ilegível ou pela metade: a próxima atualização tenta de novo
        }
    }

    // O que fazer com uma captura (clique e clique direito)

    internal void OpenFile(string path)
    {
        try
        {
            if (VideoFiles.IsVideo(path))
                OpenVideo(path);
            else
                OpenInEditor(path);
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui abrir {path} no editor", ex);
            DarkMessage.Tell(this, "Não deu para abrir a imagem", ex.Message);
        }
    }

    private ContextMenu BuildMenu()
    {
        var menu = Theme.Menu();
        MenuItem Add(string header, Action<string> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) =>
            {
                if (_menuPath is { } path)
                    action(path);
            };
            menu.Items.Add(item);
            return item;
        }
        var open = Add("Abrir no editor", OpenFile);
        var copyImage = Add("Copiar imagem", CopyImage);
        var copyFile = Add("Copiar arquivo", CopyFile);
        var pin = Add("Fixar na tela", Pin);
        // Vídeo: abre no programa do Windows, e só dá para copiar o arquivo. GIF: a imagem (um quadro) ou o arquivo (animado).
        menu.Opened += (_, _) =>
        {
            var kind = _menuPath is { } path ? KindOf(path) : MediaKind.Still;
            open.Header = kind == MediaKind.Video ? "Abrir no programa de vídeo" : "Abrir no editor";
            copyImage.Header = kind == MediaKind.Gif ? "Copiar imagem (o 1º quadro)" : "Copiar imagem";
            copyFile.Header = kind == MediaKind.Gif ? "Copiar arquivo (animado)" : "Copiar arquivo";
            copyImage.Visibility = pin.Visibility = kind == MediaKind.Video ? Visibility.Collapsed : Visibility.Visible;
            copyFile.Visibility = kind == MediaKind.Still ? Visibility.Collapsed : Visibility.Visible;
        };
        menu.Items.Add(new Separator());
        Add("Mostrar no Explorer", CaptureOutput.RevealInExplorer);
        Add("Copiar caminho", CopyPath);
        menu.Items.Add(new Separator());
        Add("Mover para a Lixeira", path => Recycle(path, confirm: true));
        return menu;
    }

    private static BitmapSource Load(string path) => ImageFiles.Load(path).Pixels.Bitmap;

    internal void CopyImage(string path)
    {
        try
        {
            var image = Load(path);
            var png = string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase) ? File.ReadAllBytes(path) : CaptureOutput.EncodePng(image);
            EditorWindow.SetClipboardImage(image, png);
            ShowNote($"Copiada: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao copiar {path}", ex);
            ShowNote($"Não deu para copiar: {ex.Message}");
        }
    }

    internal void CopyFile(string path)
    {
        try
        {
            SetClipboardFiles([path]);
            ShowNote($"Arquivo copiado: {Path.GetFileName(path)} · cole no Explorer, no WhatsApp ou no Discord");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Log.Error($"Falha ao copiar o arquivo {path}", ex);
            ShowNote($"Não deu para copiar: {ex.Message}");
        }
    }

    private void Pin(string path)
    {
        try
        {
            PinWindow.Open(Load(path));
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao fixar {path}", ex);
            ShowNote($"Não deu para fixar: {ex.Message}");
        }
    }

    private void CopyPath(string path)
    {
        try
        {
            EditorWindow.SetClipboardText(path);
            ShowNote($"Caminho copiado: {path}");
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            ShowNote($"Não deu para copiar o caminho: {ex.Message}");
        }
    }

    internal void Recycle(string path, bool confirm)
    {
        if (confirm && DarkMessage.Ask(this, "Mover para a Lixeira?", Path.GetFileName(path), "Dá para recuperar pela Lixeira do Windows.",
                MessageBoxResult.Cancel, destructive: true, ("Mover para a Lixeira", MessageBoxResult.Yes), ("Cancelar", MessageBoxResult.Cancel)) != MessageBoxResult.Yes)
            return;
        try
        {
            EditorWindow.Recycle(path);
            Log.Info($"Recentes: {path} foi para a Lixeira");
            ShowNote($"{Path.GetFileName(path)} foi para a Lixeira");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Error($"Falha ao mandar {path} para a Lixeira", ex);
            DarkMessage.Tell(this, "Não deu para apagar", ex.Message);
        }
        Refresh();
    }

    // Limpar: a lista (os arquivos ficam) ou, com confirmação, mandar as da lista para a Lixeira

    private ContextMenu? _clearMenu;

    private void OpenClearMenu(Button button)
    {
        if (_clearMenu is null)
        {
            _clearMenu = Theme.Menu();
            var clear = new MenuItem { Header = "Limpar a lista", ToolTip = "Os arquivos continuam na pasta; daqui em diante só aparecem as capturas novas." };
            clear.Click += (_, _) => ClearList();
            var all = new MenuItem { Header = "Mostrar todas de novo" };
            all.Click += (_, _) => ShowAll();
            var recycle = new MenuItem();
            recycle.Click += (_, _) => RecycleAll(confirm: true);
            _clearMenu.Items.Add(clear);
            _clearMenu.Items.Add(all);
            _clearMenu.Items.Add(new Separator());
            _clearMenu.Items.Add(recycle);
            _clearMenu.Opened += (_, _) =>
            {
                clear.IsEnabled = recycle.IsEnabled = _files.Count > 0;
                all.Visibility = ClearedAt is null ? Visibility.Collapsed : Visibility.Visible;
                recycle.Header = _files.Count == 1 ? "Mover a captura da lista para a Lixeira…" : $"Mover as {_files.Count} capturas da lista para a Lixeira…";
            };
        }
        _clearMenu.PlacementTarget = button;
        _clearMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        _clearMenu.IsOpen = true;
    }

    /// <summary>Esvazia a lista sem apagar nada: dali em diante só aparecem as imagens novas.</summary>
    internal void ClearList()
    {
        SetClearedAt(DateTime.Now);
        ShowNote("Lista limpa. Os arquivos continuam na pasta; as próximas capturas aparecem aqui.");
    }

    /// <summary>Volta a mostrar todas as imagens da pasta.</summary>
    internal void ShowAll()
    {
        SetClearedAt(null);
        ShowNote("Mostrando todas as capturas da pasta de novo.");
    }

    private void SetClearedAt(DateTime? when)
    {
        ClearedAt = when;
        ClearedAtChanged?.Invoke(when);
        Refresh();
    }

    /// <summary>Manda para a Lixeira as imagens que estão na lista (no máximo as 60 mostradas), depois de perguntar.</summary>
    internal void RecycleAll(bool confirm)
    {
        var files = _files.ToArray();
        if (files.Length == 0)
            return;
        var what = files.Length == 1 ? "1 captura" : $"{files.Length} capturas";
        if (confirm && DarkMessage.Ask(this, $"Mover {what} para a Lixeira?", $"As que estão na lista, de {_folder}.",
                "Dá para recuperar pela Lixeira do Windows. Imagens que não estão na lista continuam na pasta.",
                MessageBoxResult.Cancel, destructive: true, ("Mover para a Lixeira", MessageBoxResult.Yes), ("Cancelar", MessageBoxResult.Cancel)) != MessageBoxResult.Yes)
            return;
        int done = 0, failed = 0;
        foreach (var path in files)
        {
            try
            {
                EditorWindow.Recycle(path);
                done++;
            }
            catch (OperationCanceledException)
            {
                // Pasta sem Lixeira (pendrive, rede): a pessoa desistiu no aviso de apagar de vez; as outras ficam.
                Log.Info($"Recentes: parou na Lixeira em {path}");
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Falha ao mandar {path} para a Lixeira", ex);
                failed++;
            }
        }
        Log.Info($"Recentes: {done} de {files.Length} capturas foram para a Lixeira");
        Refresh();
        ShowNote(done + failed < files.Length ? $"Parado: {done} de {files.Length} foram apagadas"
            : failed > 0 ? $"{done} foram para a Lixeira; {failed} não deu para apagar (estão abertas em outro programa?)"
            : files.Length == 1 ? "1 captura foi para a Lixeira" : $"{what} foram para a Lixeira");
    }

    private void ShowNote(string text)
    {
        _note.Text = text;
        _noteTimer.Stop();
        _noteTimer.Start();
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
