using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Captura.Editor;
using Captura.Infrastructure;
using Captura.Native;
using Captura.Output;

namespace Captura.Batch;

/// <summary>
/// "Converter ou juntar imagens": uma lista de arquivos (arrastados, adicionados, vindos do
/// "Enviar para" do Explorer ou da pasta aberta no visualizador) e duas ações: converter ou
/// reduzir cada uma para uma pasta nova, ou juntar todas num PDF, uma por página, na ordem da lista.
/// O trabalho roda em threads de fundo; a janela continua respondendo e dá para parar.
/// </summary>
internal sealed class BatchWindow : DarkDialog
{
    private const int ThumbPixels = 96;
    private static readonly int[] Sides = [0, 3840, 2560, 1920, 1280];
    private static readonly string[] SideLabels = ["Não", "3840", "2560", "1920", "1280"];
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly Brush ListBackground = (Brush)new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1B)).GetAsFrozen();
    private static readonly Brush PanelBackground = (Brush)new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2C)).GetAsFrozen();
    private static readonly Brush Line = (Brush)new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)).GetAsFrozen();

    // Um por thread, como o dos botões: os testes abrem janelas em várias.
    [ThreadStatic]
    private static ControlTemplate? _itemTemplate;

    private readonly ListBox _list;
    private readonly TextBlock _empty;
    private readonly TextBlock _summary;
    private readonly Panel _toolbar;
    private readonly Panel _options;
    private readonly Panel _mode;
    private readonly StackPanel _convertOptions;
    private readonly StackPanel _pdfOptions;
    private readonly Slider _convertQuality;
    private readonly ToggleButton _removeLocation;
    private readonly TextBlock _folderText;
    private readonly ToggleButton _margin;
    private readonly ToggleButton _document;
    private readonly Slider _pdfQuality;
    private readonly ProgressBar _progress;
    private readonly TextBlock _status;
    private readonly StackPanel _results;
    private readonly Button _start;
    private readonly Button _close;
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);

    private bool _pdf;
    private BatchFormat _format = BatchFormat.Jpeg;
    private int _convertSide;
    private bool _a4 = true;
    private int _pdfSide = 2560;
    private string? _customFolder;
    private CancellationTokenSource? _cancel;
    private volatile bool _closed;

    private BatchWindow(IEnumerable<string> files)
        : base("Converter ou juntar imagens")
    {
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 920;
        Height = 640;
        MinWidth = 780;
        MinHeight = 520;
        AllowDrop = true;

        // Lista de arquivos, à esquerda
        _list = new ListBox
        {
            SelectionMode = SelectionMode.Extended,
            Background = ListBackground,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Foreground = Brushes.White,
            Padding = new Thickness(4),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.PreviewKeyDown += OnListKey;
        _list.SelectionChanged += (_, _) =>
        {
            UpdateSummary();
            // Com a pré-visualização aberta, as setas da lista trocam a imagem mostrada.
            Preview.PreviewWindow.Follow(FocusedPath(), this);
        };
        _empty = new TextBlock
        {
            Text = "Arraste imagens ou pastas para cá,\nou clique em Adicionar.",
            Foreground = Dim,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var listArea = new Grid { Children = { _list, _empty } };

        var add = MakeButton("Adicionar…", AskFiles, accent: false);
        var remove = MakeButton("Remover", RemoveSelected, accent: false);
        remove.ToolTip = "Tira da lista as selecionadas (Delete); os arquivos não são apagados";
        var up = MakeButton("▲", () => MoveSelected(-1), accent: false);
        up.ToolTip = "Subir (Alt+↑): a ordem da lista é a ordem das páginas do PDF";
        var down = MakeButton("▼", () => MoveSelected(1), accent: false);
        down.ToolTip = "Descer (Alt+↓)";
        var byName = MakeButton("Nome", SortByName, accent: false);
        byName.ToolTip = "Ordenar pelo nome do arquivo, como no Explorer";
        var byDate = MakeButton("Data", SortByDate, accent: false);
        byDate.ToolTip = "Ordenar pela data em que a foto foi tirada (ou pela data do arquivo)";
        var clear = MakeButton("Limpar", ClearList, accent: false);
        clear.ToolTip = "Tirar todas da lista";
        _toolbar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var button in new[] { add, remove, up, down })
            AddSpaced(_toolbar, button);
        _toolbar.Children.Add(new TextBlock { Text = "Ordenar:", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) });
        foreach (var button in new[] { byName, byDate, clear })
            AddSpaced(_toolbar, button);
        _summary = new TextBlock { Foreground = Dim, FontSize = 11.5, Margin = new Thickness(2, 0, 0, 8) };
        var left = new DockPanel();
        DockPanel.SetDock(_summary, Dock.Top);
        DockPanel.SetDock(_toolbar, Dock.Bottom);
        left.Children.Add(_summary);
        left.Children.Add(_toolbar);
        left.Children.Add(listArea);

        // Opções, à direita
        _mode = MakeChoice(["Converter", "Juntar em PDF"], 0, i => SetMode(pdf: i == 1),
            ["Uma cópia de cada imagem, em outro formato ou menor", "Um PDF só, com uma imagem por página"]);

        _convertQuality = MakeQuality(85, out var convertQualityRow);
        _removeLocation = MakeToggle("Remover localização", "As cópias em JPEG saem sem o lugar onde a foto foi tirada", () => { });
        _removeLocation.IsChecked = true;
        _folderText = new TextBlock { Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var changeFolder = MakeButton("Mudar…", AskFolder, accent: false);
        changeFolder.Margin = new Thickness(8, 0, 0, 0);
        var folderRow = new DockPanel();
        DockPanel.SetDock(changeFolder, Dock.Right);
        folderRow.Children.Add(changeFolder);
        folderRow.Children.Add(_folderText);
        _convertOptions = new StackPanel
        {
            Children =
            {
                Header("Formato"),
                MakeChoice(["JPEG", "PNG", "Manter"], 0, i =>
                {
                    _format = (BatchFormat)i;
                    _convertQuality.IsEnabled = _format != BatchFormat.Png;
                }, ["Fotos menores; bom para enviar", "Sem perda; bom para prints", "O mesmo formato de cada uma (WebP, HEIC e AVIF viram JPEG)"]),
                Header("Reduzir (lado maior, em pixels)"),
                MakeChoice(SideLabels, 0, i => _convertSide = Sides[i]),
                convertQualityRow,
                Spaced(_removeLocation, 14),
                Header("Salvar em"),
                folderRow,
                Note("As originais não mudam. Se já houver um arquivo com o mesmo nome, a cópia ganha (2), (3)…"),
            },
        };

        _pdfQuality = MakeQuality(80, out var pdfQualityRow);
        _margin = MakeToggle("Margem branca", "1 cm de margem em volta da imagem", () => { });
        _margin.IsChecked = true;
        _document = MakeToggle("Documento", "Foto de papel, receita ou anotação: fundo branco, texto escuro e sem sombra", () => { });
        var toggles = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        AddSpaced(toggles, _margin);
        AddSpaced(toggles, _document);
        _pdfOptions = new StackPanel
        {
            Visibility = Visibility.Collapsed,
            Children =
            {
                Header("Página"),
                MakeChoice(["A4", "Tamanho da imagem"], 0, i =>
                {
                    _a4 = i == 0;
                    _margin.IsEnabled = _a4;
                }, ["Folha A4, deitada para imagens largas", "Cada página do tamanho da sua imagem"]),
                toggles,
                Header("Reduzir (lado maior, em pixels)"),
                MakeChoice(SideLabels, Array.IndexOf(Sides, _pdfSide), i => _pdfSide = Sides[i],
                    ["JPEG entra sem perder nada; o PDF pode ficar grande", null, null, null, null]),
                pdfQualityRow,
                Note("Uma imagem por página, na ordem da lista. Prints e PNG entram sem perda."),
            },
        };
        _options = new StackPanel { Children = { Header("O que fazer", top: 0), _mode, _convertOptions, _pdfOptions } };
        var right = new Border
        {
            Width = 330,
            Margin = new Thickness(16, 0, 0, 0),
            Padding = new Thickness(16, 14, 16, 14),
            Background = PanelBackground,
            CornerRadius = new CornerRadius(8),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _options },
        };

        // Rodapé: progresso, resultado e botões
        _progress = new ProgressBar { Height = 4, Foreground = Accent, Background = Line, BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6) };
        _status = new TextBlock { Foreground = Dim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _results = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        _start = MakeButton("Converter", Start, accent: true);
        _start.IsDefault = true;
        _close = MakeButton("Fechar", CloseOrStop, accent: false);
        _close.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 0, 0), Children = { _start, _close } };
        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _progress, _status, _results } });

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(right, Dock.Right);
        root.Children.Add(footer);
        root.Children.Add(right);
        root.Children.Add(left);
        Content = root;

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        Drop += OnDrop;
        Closing += (_, _) => _cancel?.Cancel(); // o arquivo da vez termina; os outros não começam
        Closed += (_, _) =>
        {
            _closed = true;
            Preview.PreviewWindow.CloseFor(this);
        };

        AddFiles(files);
        UpdateSummary();
    }

    /// <summary>Abre a janela com estes arquivos (e pastas, que entram com as imagens de dentro).</summary>
    public static BatchWindow Open(IEnumerable<string> files, string? select = null)
    {
        var window = new BatchWindow(files);
        window.Show();
        if (!window.Activate())
        {
            // Aberta pelo "Enviar para", o Windows pode recusar o foco: pelo menos vem para a frente.
            window.Topmost = true;
            window.Topmost = false;
        }
        if (select is not null)
            window.Select(select);
        Log.Info($"Lote aberto com {window._paths.Count} imagens");
        return window;
    }

    /// <summary>Cria sem mostrar (os testes posicionam fora da tela antes do Show).</summary>
    internal static BatchWindow Create(IEnumerable<string> files) => new(files);

    /// <summary>"Abrir pasta" e "Abrir PDF" no fim; os testes trocam (para não abrir janelas na tela).</summary>
    internal static Action<string> OpenPath { get; set; } = path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    /// <summary>"Mostrar na pasta" no fim; os testes trocam.</summary>
    internal static Action<string> Reveal { get; set; } = CaptureOutput.RevealInExplorer;

    internal IReadOnlyList<string> Files => _list.Items.Cast<ListBoxItem>().Select(item => ((Entry)item.Tag).Path).ToList();

    internal bool IsBusy => _cancel is not null;

    internal string StatusText => _status.Text;

    /// <summary>Quantas linhas já ganharam miniatura e dimensões (os testes esperam todas antes do print).</summary>
    internal int DetailsShown { get; private set; }

    internal bool PdfMode
    {
        get => _pdf;
        set => ((RadioButton)_mode.Children[value ? 1 : 0]).IsChecked = true;
    }

    // Lista

    /// <summary>Uma linha da lista: o arquivo e o que já se sabe dele (a miniatura e a data chegam depois).</summary>
    private sealed class Entry(string path, long length, DateTime modified)
    {
        public string Path { get; } = path;
        public long Length { get; } = length;
        public DateTime Modified { get; } = modified;
        public DateTime? Taken { get; set; }

        /// <summary>A miniatura e a data já chegaram do segundo plano.</summary>
        public bool Read { get; set; }
        public TextBlock Number { get; } = new() { Foreground = Dim, FontSize = 11.5, Width = 28, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        public Image Thumb { get; } = new() { Width = 48, Height = 48, Stretch = Stretch.Uniform };
        public TextBlock Info { get; } = new() { Foreground = Dim, FontSize = 11.5, Text = EditorWindow.FormatSize(length) };
    }

    /// <summary>O que a miniatura descobriu do arquivo (sem decodificar a imagem inteira).</summary>
    private sealed record Details(BitmapSource? Thumb, int Width, int Height, DateTime? Taken, string? Error);

    internal void AddFiles(IEnumerable<string> paths)
    {
        var added = new List<Entry>();
        foreach (var path in Expand(paths))
        {
            if (!_paths.Add(path))
                continue; // já está na lista
            var file = new FileInfo(path);
            var entry = new Entry(path, file.Length, file.LastWriteTime);
            _list.Items.Add(MakeItem(entry));
            added.Add(entry);
        }
        if (added.Count == 0)
            return;
        Renumber();
        UpdateSummary();
        LoadDetails(added);
    }

    /// <summary>Arquivos de imagem que existem; pastas entram com as imagens de dentro (sem subpastas), na ordem do Explorer.</summary>
    private static IEnumerable<string> Expand(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                var inside = Directory.EnumerateFiles(path).Where(ImageFiles.IsImage).ToArray();
                Array.Sort(inside, (a, b) => NativeMethods.StrCmpLogicalW(System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b)));
                foreach (var file in inside)
                    yield return System.IO.Path.GetFullPath(file);
            }
            else if (File.Exists(path) && ImageFiles.IsImage(path))
            {
                yield return System.IO.Path.GetFullPath(path);
            }
        }
    }

    private ListBoxItem MakeItem(Entry entry)
    {
        var frame = new Border
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(4),
            Background = Line,
            Margin = new Thickness(0, 0, 12, 0),
            Child = entry.Thumb,
        };
        RenderOptions.SetBitmapScalingMode(entry.Thumb, BitmapScalingMode.HighQuality);
        var name = new TextBlock { Text = System.IO.Path.GetFileName(entry.Path), FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new DockPanel();
        DockPanel.SetDock(entry.Number, Dock.Left);
        DockPanel.SetDock(frame, Dock.Left);
        row.Children.Add(entry.Number);
        row.Children.Add(frame);
        row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, entry.Info } });
        return new ListBoxItem { Content = row, Tag = entry, ToolTip = entry.Path, Template = ItemTemplate, Foreground = Brushes.White };
    }

    private static ControlTemplate ItemTemplate => _itemTemplate ??= Ui.Theme.Parse<ControlTemplate>("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListBoxItem">
            <Border Name="Box" Background="Transparent" CornerRadius="5" Padding="4,4,8,4" Margin="0,1">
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
        """);

    /// <summary>Miniatura, dimensões e data de cada arquivo, lidas em segundo plano (uma por vez).</summary>
    private void LoadDetails(IReadOnlyList<Entry> entries) => Task.Run(() =>
    {
        foreach (var entry in entries)
        {
            if (_closed)
                return;
            var details = Peek(entry.Path);
            Dispatcher.BeginInvoke(() => ShowDetails(entry, details));
        }
    });

    private static Details Peek(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            BitmapMetadata? metadata = null;
            try
            {
                metadata = frame.Metadata as BitmapMetadata;
            }
            catch (NotSupportedException)
            {
                // BMP, ICO: sem metadados
            }
            var orientation = ImageFiles.Orientation(metadata);
            int width = frame.PixelWidth, height = frame.PixelHeight;
            var taken = PhotoInfo.TakenAt(metadata);

            // Decodifica já pequena (o JPEG faz isso quase de graça) e gira como a foto fica de pé.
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
            // A mesma matriz do editor (o Orient): giro e espelho. Só o giro deixava espelhadas as fotos de
            // orientação 2, 4, 5 e 7 (a conversão e o PDF já saíam certos).
            var matrix = ImageFiles.OrientationMatrix(orientation);
            BitmapSource shown = matrix.IsIdentity ? thumb : new TransformedBitmap(thumb, new MatrixTransform(matrix));
            shown.Freeze();
            return orientation >= 5 ? new Details(shown, height, width, taken, null) : new Details(shown, width, height, taken, null);
        }
        catch (Exception ex)
        {
            return new Details(null, 0, 0, null, ex.Message); // a conversão vai acusar o mesmo problema
        }
    }

    private void ShowDetails(Entry entry, Details details)
    {
        entry.Thumb.Source = details.Thumb;
        entry.Taken = details.Taken;
        entry.Read = true;
        var parts = new List<string>();
        if (details.Error is not null)
            parts.Add("não deu para ler a imagem");
        else
            parts.Add($"{details.Width} × {details.Height}");
        parts.Add(EditorWindow.FormatSize(entry.Length));
        if (details.Taken is { } taken)
            parts.Add(taken.ToString("dd/MM/yyyy HH:mm", Portuguese));
        entry.Info.Text = string.Join("  ·  ", parts);
        DetailsShown++;
    }

    private void Renumber()
    {
        for (var i = 0; i < _list.Items.Count; i++)
            ((Entry)((ListBoxItem)_list.Items[i]).Tag).Number.Text = (i + 1).ToString(CultureInfo.InvariantCulture);
    }

    private void Select(string path)
    {
        var item = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => string.Equals(((Entry)i.Tag).Path, path, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return;
        _list.SelectedItem = item;
        _list.ScrollIntoView(item);
    }

    /// <summary>Espaço na lista: pré-visualiza a imagem selecionada (a do cursor, com várias); Espaço de novo fecha.</summary>
    internal void PreviewSpace()
    {
        if (FocusedPath() is { } path)
            Preview.PreviewWindow.Toggle(path, this, Neighbor);
        else
            Preview.PreviewWindow.CloseFor(this);
    }

    /// <summary>A linha com o cursor do teclado, se está selecionada; senão a primeira selecionada.</summary>
    private string? FocusedPath()
    {
        var item = Keyboard.FocusedElement is ListBoxItem { IsSelected: true } focused && _list.Items.Contains(focused)
            ? focused
            : _list.SelectedItem as ListBoxItem;
        return (item?.Tag as Entry)?.Path;
    }

    private string? Neighbor(string path, int delta)
    {
        var files = Files;
        var index = files.ToList().FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        var next = index + delta;
        if (index < 0 || next < 0 || next >= files.Count)
            return null;
        Select(files[next]);
        return files[next];
    }

    /// <summary>Seleciona uma linha (os testes, no lugar do clique).</summary>
    internal void SelectAt(int index) => _list.SelectedIndex = index;

    private void AskFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Adicionar imagens",
            Filter = ImageFiles.OpenFilter,
            Multiselect = true,
            InitialDirectory = Files.Count > 0
                ? System.IO.Path.GetDirectoryName(Files[^1])
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog(this) == true)
            AddFiles(dialog.FileNames);
    }

    internal void RemoveSelected()
    {
        if (IsBusy)
            return;
        var index = _list.SelectedIndex;
        foreach (var item in _list.SelectedItems.Cast<ListBoxItem>().ToList())
        {
            _list.Items.Remove(item);
            _paths.Remove(((Entry)item.Tag).Path);
        }
        if (_list.Items.Count > 0 && index >= 0)
            _list.SelectedIndex = Math.Min(index, _list.Items.Count - 1);
        Renumber();
        UpdateSummary();
    }

    /// <summary>Sobe (-1) ou desce (+1) as selecionadas uma posição, mantendo a ordem entre elas.</summary>
    internal void MoveSelected(int direction)
    {
        if (IsBusy || _list.SelectedItems.Count == 0)
            return;
        var items = _list.Items.Cast<ListBoxItem>().ToList();
        var selected = _list.SelectedItems.Cast<ListBoxItem>().ToHashSet();
        var order = direction < 0 ? Enumerable.Range(1, items.Count - 1) : Enumerable.Range(0, items.Count - 1).Reverse();
        foreach (var i in order)
        {
            var j = i + direction;
            if (selected.Contains(items[i]) && !selected.Contains(items[j]))
                (items[i], items[j]) = (items[j], items[i]);
        }
        Reorder(items);
        foreach (var item in selected)
            _list.SelectedItems.Add(item);
        _list.ScrollIntoView(direction < 0 ? items.First(selected.Contains) : items.Last(selected.Contains));
    }

    private void SortByName() => Reorder(_list.Items.Cast<ListBoxItem>().OrderBy(i => System.IO.Path.GetFileName(((Entry)i.Tag).Path), LogicalComparer.Instance));

    private void SortByDate()
    {
        // As datas que o segundo plano ainda não leu são lidas agora: senão a ordem (e a do PDF) dependeria
        // de quanto já tinha carregado, com as fotos sem data lida ordenadas pela data de cópia.
        foreach (var entry in _list.Items.Cast<ListBoxItem>().Select(i => (Entry)i.Tag).Where(e => !e.Read && e.Taken is null))
            entry.Taken = TakenAt(entry.Path);
        Reorder(_list.Items.Cast<ListBoxItem>()
            .OrderBy(i => ((Entry)i.Tag).Taken ?? ((Entry)i.Tag).Modified)
            .ThenBy(i => System.IO.Path.GetFileName(((Entry)i.Tag).Path), LogicalComparer.Instance));
    }

    private static DateTime? TakenAt(string path)
    {
        try
        {
            return PhotoInfo.TakenAt(ImageFiles.MetadataOf(path));
        }
        catch (Exception)
        {
            return null; // sem data legível: vale a do arquivo
        }
    }

    private void Reorder(IEnumerable<ListBoxItem> order)
    {
        if (IsBusy)
            return;
        var items = order.ToList();
        _list.SelectedItems.Clear();
        _list.Items.Clear();
        foreach (var item in items)
            _list.Items.Add(item);
        Renumber();
    }

    private void ClearList()
    {
        if (IsBusy)
            return;
        _list.Items.Clear();
        _paths.Clear();
        UpdateSummary();
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Delete)
            RemoveSelected();
        else if (key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
            PreviewSpace();
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
            MoveSelected(key == Key.Up ? -1 : 1);
        else
            return;
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !IsBusy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (!IsBusy && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            AddFiles(files);
    }

    // Opções

    private void SetMode(bool pdf)
    {
        _pdf = pdf;
        _convertOptions.Visibility = pdf ? Visibility.Collapsed : Visibility.Visible;
        _pdfOptions.Visibility = pdf ? Visibility.Visible : Visibility.Collapsed;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var count = _list.Items.Count;
        _empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var total = _list.Items.Cast<ListBoxItem>().Sum(i => ((Entry)i.Tag).Length);
        var selected = _list.SelectedItems.Count;
        _summary.Text = count == 0
            ? "Nenhuma imagem"
            : $"{Plural(count, "imagem", "imagens")} · {EditorWindow.FormatSize(total)}" + (selected > 1 ? $" · {selected} selecionadas" : "");
        _start.Content = _pdf ? count == 1 ? "Criar PDF" : $"Criar PDF ({count} páginas)" : $"Converter {Plural(count, "imagem", "imagens")}";
        _start.IsEnabled = count > 0 && !IsBusy;
        _folderText.Text = OutputFolder() ?? "(a pasta da primeira imagem)\\Convertidas";
        _folderText.ToolTip = _folderText.Text;
    }

    /// <summary>Onde as cópias vão: a pasta escolhida, ou "Convertidas" dentro da pasta da primeira imagem.</summary>
    private string? OutputFolder() => _customFolder
        ?? (_list.Items.Count > 0 ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Files[0])!, "Convertidas") : null);

    private void AskFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Onde salvar as imagens convertidas" };
        if (OutputFolder() is { } current)
            dialog.InitialDirectory = Directory.Exists(current) ? current : System.IO.Path.GetDirectoryName(current);
        if (dialog.ShowDialog(this) != true)
            return;
        _customFolder = dialog.FolderName;
        UpdateSummary();
    }

    private Slider MakeQuality(int value, out FrameworkElement row)
    {
        var number = new TextBlock { Text = value.ToString(CultureInfo.InvariantCulture), Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Width = 30, TextAlignment = TextAlignment.Right };
        var slider = new Slider
        {
            Minimum = 40,
            Maximum = 100,
            Value = value,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            SmallChange = 1,
            LargeChange = 5,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Mais alto = mais fiel e arquivo maior. 80 a 90 já é difícil de ver diferença.",
        };
        slider.ValueChanged += (_, e) => number.Text = e.NewValue.ToString("0", CultureInfo.InvariantCulture);
        var line = new DockPanel();
        DockPanel.SetDock(number, Dock.Right);
        line.Children.Add(number);
        line.Children.Add(slider);
        var panel = new StackPanel { Children = { Header("Qualidade do JPEG"), line } };
        slider.IsEnabledChanged += (_, _) => panel.Opacity = slider.IsEnabled ? 1 : 0.4;
        row = panel;
        return slider;
    }

    // Converter e montar o PDF

    private void Start()
    {
        if (IsBusy || _list.Items.Count == 0)
            return;
        if (!_pdf)
        {
            StartConvert();
            return;
        }
        var first = Files[0];
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Salvar o PDF",
            Filter = "PDF|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = System.IO.Path.GetFileNameWithoutExtension(first) + ".pdf",
            InitialDirectory = System.IO.Path.GetDirectoryName(first),
        };
        if (dialog.ShowDialog(this) == true)
            StartPdf(dialog.FileName);
    }

    /// <summary>Converte tudo para a pasta de saída, algumas imagens ao mesmo tempo (até 3).</summary>
    internal void StartConvert()
    {
        var files = Files;
        var folder = OutputFolder()!;
        var options = new ConvertOptions(_format, _convertSide, (int)_convertQuality.Value, _removeLocation.IsChecked == true);
        var queue = new ConcurrentQueue<string>(files);
        var results = new List<ConvertResult>();
        var failed = new List<(string File, Exception Error)>();
        var cancel = BeginWork(files.Count, "Convertendo…");
        var workers = Math.Min(files.Count, Math.Clamp(Environment.ProcessorCount / 2, 1, 3));
        var running = workers;
        Log.Info($"Lote: convertendo {files.Count} imagens para {folder} ({options})");
        StartThreads(workers, () =>
        {
            while (!cancel.IsCancellationRequested && queue.TryDequeue(out var file))
            {
                ConvertResult? result = null;
                Exception? error = null;
                try
                {
                    result = ImageBatch.Convert(file, folder, options);
                }
                catch (Exception ex)
                {
                    error = ex; // anotada; as outras seguem
                }
                Dispatcher.BeginInvoke(() =>
                {
                    if (result is not null)
                        results.Add(result);
                    else
                        failed.Add((file, error!));
                    var done = results.Count + failed.Count;
                    Advance(done, $"Convertendo {done} de {files.Count}…");
                });
            }
            // Cada thread entrega os resultados antes de sair: a última a sair fecha a conta.
            if (Interlocked.Decrement(ref running) == 0)
                Dispatcher.BeginInvoke(() => FinishConvert(folder, results, failed, cancel.IsCancellationRequested));
        });
    }

    /// <summary>Monta o PDF num arquivo temporário ao lado do destino e só no fim o põe no lugar.</summary>
    internal void StartPdf(string target)
    {
        var files = Files;
        var options = new PdfOptions(_a4, _margin.IsChecked == true, _document.IsChecked == true, _pdfSide, (int)_pdfQuality.Value);
        var partial = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target)!, $"~{System.IO.Path.GetFileNameWithoutExtension(target)}.parcial.pdf");
        var cancel = BeginWork(files.Count, "Montando o PDF…");
        Log.Info($"Lote: PDF com {files.Count} imagens em {target} ({options})");
        StartThreads(1, () =>
        {
            PdfResult? result = null;
            Exception? error = null;
            try
            {
                using (var stream = File.Create(partial))
                {
                    result = PdfBook.Create(files, stream, System.IO.Path.GetFileNameWithoutExtension(target), options,
                        page => Dispatcher.BeginInvoke(() => Advance(page, $"Montando o PDF: imagem {page} de {files.Count}…")), cancel);
                }
                File.Move(partial, target, overwrite: true);
            }
            catch (Exception ex)
            {
                error = ex;
                try
                {
                    File.Delete(partial);
                }
                catch (Exception)
                {
                    // fica o temporário; não atrapalha (e um erro aqui, numa thread solta, derrubaria o app)
                }
            }
            Dispatcher.BeginInvoke(() => FinishPdf(target, result, error));
        });
    }

    private CancellationToken BeginWork(int total, string status)
    {
        _cancel = new CancellationTokenSource();
        _results.Children.Clear();
        _progress.Maximum = total;
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        _status.Text = status;
        _options.IsEnabled = _toolbar.IsEnabled = false;
        _start.IsEnabled = false;
        _close.Content = "Parar";
        return _cancel.Token;
    }

    private void Advance(int done, string status)
    {
        _progress.Value = done;
        if (_cancel?.IsCancellationRequested != true)
            _status.Text = status;
    }

    private void EndWork()
    {
        _cancel?.Dispose();
        _cancel = null;
        _progress.Visibility = Visibility.Collapsed;
        _options.IsEnabled = _toolbar.IsEnabled = true;
        _close.Content = "Fechar";
        UpdateSummary();
    }

    private void FinishConvert(string folder, List<ConvertResult> results, List<(string File, Exception Error)> failed, bool stopped)
    {
        EndWork();
        var before = results.Sum(r => r.Before);
        var after = results.Sum(r => r.After);
        var text = stopped
            ? $"Parado. {Plural(results.Count, "imagem convertida", "imagens convertidas")} antes de parar."
            : $"{Plural(results.Count, "imagem convertida", "imagens convertidas")}" + (results.Count > 0 ? $": de {EditorWindow.FormatSize(before)} para {EditorWindow.FormatSize(after)}." : ".");
        _status.Text = text + Failures(failed);
        Log.Info($"Lote: {results.Count} convertidas em {folder} ({before} → {after} bytes), {failed.Count} com erro{(stopped ? ", parado" : "")}");
        if (results.Count > 0)
            AddResult("Abrir pasta", () => OpenPath(folder));
    }

    private void FinishPdf(string target, PdfResult? result, Exception? error)
    {
        EndWork();
        if (error is OperationCanceledException)
        {
            _status.Text = "Parado. O PDF não foi criado.";
            return;
        }
        if (error is not null || result is null)
        {
            Log.Error($"Lote: falha ao criar {target}", error);
            _status.Text = $"Não deu para criar o PDF: {error?.Message}";
            return;
        }
        var size = new FileInfo(target).Length;
        _status.Text = $"PDF pronto: {Plural(result.Pages, "página", "páginas")}, {EditorWindow.FormatSize(size)}." + Failures(result.Failed);
        Log.Info($"Lote: PDF {target} com {result.Pages} páginas ({size} bytes), {result.Failed.Count} imagens de fora");
        AddResult("Abrir PDF", () => OpenPath(target));
        AddResult("Mostrar na pasta", () => Reveal(target));
    }

    private static string Failures(IReadOnlyList<(string File, Exception Error)> failed)
    {
        foreach (var (file, error) in failed)
            Log.Warn($"Lote: {file} não entrou ({error.GetType().Name}: {error.Message})");
        if (failed.Count == 0)
            return "";
        var names = string.Join(", ", failed.Take(3).Select(f => System.IO.Path.GetFileName(f.File))) + (failed.Count > 3 ? "…" : "");
        return $" {Plural(failed.Count, "não deu certo", "não deram certo")}: {names} (detalhes no log).";
    }

    private void AddResult(string text, Action action)
    {
        var button = MakeButton(text, action, accent: false);
        AddSpaced(_results, button);
    }

    private void CloseOrStop()
    {
        if (_cancel is null)
        {
            Close();
            return;
        }
        _cancel.Cancel();
        _status.Text = "Parando depois da imagem atual…";
    }

    /// <summary>Threads STA de fundo: o WPF só redimensiona (DrawingVisual) em STA.</summary>
    private static void StartThreads(int count, Action work)
    {
        for (var i = 0; i < count; i++)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    // Exceção solta numa thread derruba o processo inteiro, com as edições abertas no editor.
                    Log.Error("Lote: erro inesperado na thread de trabalho", ex);
                }
                Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
            })
            { IsBackground = true, Name = "Captura lote" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    // Pedacinhos da interface

    private static TextBlock Header(string text, double top = 14) =>
        new() { Text = text, Foreground = Dim, FontSize = 11.5, Margin = new Thickness(0, top, 0, 6) };

    private static TextBlock Note(string text) =>
        new() { Text = text, Foreground = Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };

    private static FrameworkElement Spaced(FrameworkElement element, double top)
    {
        element.Margin = new Thickness(0, top, 0, 0);
        element.HorizontalAlignment = HorizontalAlignment.Left;
        return element;
    }

    private static void AddSpaced(Panel panel, FrameworkElement element)
    {
        element.Margin = new Thickness(0, 0, 6, 6);
        panel.Children.Add(element);
    }

    private static string Plural(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    /// <summary>A ordem do Explorer ("2" antes de "10").</summary>
    private sealed class LogicalComparer : IComparer<string>
    {
        public static LogicalComparer Instance { get; } = new();

        public int Compare(string? x, string? y) => NativeMethods.StrCmpLogicalW(x ?? "", y ?? "");
    }
}
