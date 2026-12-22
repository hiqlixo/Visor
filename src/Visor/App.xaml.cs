using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Visor.Editor;
using Visor.Hotkeys;
using Visor.Infrastructure;
using Visor.Settings;
using Visor.Tray;

namespace Visor;

/// <summary>
/// Ponto de entrada. O app vive na bandeja; ações chegam por atalho global, pelo menu
/// da bandeja ou pela linha de comando (<c>Visor.exe area</c>, repassado à instância aberta).
/// </summary>
public partial class App : Application
{
    private SingleInstance? _instance;
    private AppSettings _settings = new();
    private AppState _state = new();
    private TrayIcon? _tray;
    private HotkeyService? _hotkeys;
    private CaptureController? _controller;
    private Preview.ExplorerSpace? _explorerSpace;
    private Ink.ScreenInk? _ink;
    private System.Windows.Threading.DispatcherTimer? _inkSave;
    private UpdateCheck? _updates;
    private DispatcherTimer? _updateTimer;
    private string? _appliedJson;     // as configurações como foram lidas ou gravadas por último
    private DateTime? _settingsStamp; // e a data do settings.json naquele momento (mudou = editado à mão)

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Comando e argumentos separados por tabulação: "edit\tC:\pasta\arquivo.png". Um arquivo
        // sozinho ("Abrir com", arrastar para o .exe) é o mesmo que "edit arquivo". Caminhos vão
        // completos, porque a instância aberta roda em outra pasta.
        var command = e.Args.Length switch
        {
            0 => null,
            _ when File.Exists(e.Args[0]) => $"edit\t{Path.GetFullPath(e.Args[0])}",
            _ => string.Join('\t', e.Args.Select(a => File.Exists(a) || Directory.Exists(a) ? Path.GetFullPath(a) : a.Trim())),
        };

        _instance = new SingleInstance();
        if (command == "uninstall")
        {
            Uninstall();
            return;
        }
        if (!_instance.IsFirst)
        {
            // Já tem um Visor aberto: entrega o comando para ele e sai.
            Shutdown(_instance.SendToFirst(command ?? "show") ? 0 : 1);
            return;
        }

        Log.Info($"{AppInfo.Name} {typeof(App).Assembly.GetName().Version?.ToString(3)} iniciando (pid {Environment.ProcessId}, .NET {Environment.Version}, {Environment.ProcessPath})");
        HookUnhandledExceptions();

        _settings = AppSettings.Load(out var firstRun, out var settingsProblem);
        RememberSettings();
        _state = AppState.Load();
        _ink = new Ink.ScreenInk();
        Ink.ScreenInk.Current = _ink;
        _ink.StyleChanged += SaveInkStyleSoon;
        ApplyEditorSettings();
        EditorWindow.CustomColor = ParseColor(_state.EditorColor);
        EditorWindow.CustomColorChanged = color =>
        {
            _state.EditorColor = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            _state.Save();
        };
        Output.RecentWindow.ClearedAt = _state.RecentClearedAt;
        Output.RecentWindow.ClearedAtChanged = when =>
        {
            _state.RecentClearedAt = when;
            _state.Save();
        };
        Board.BoardWindow.LastFile = _state.LastBoard;
        Board.BoardWindow.LastFileChanged = file =>
        {
            _state.LastBoard = file;
            _state.Save();
        };
        Selection.SelectionSession.LoupeHidden = _state.LoupeHidden;
        Selection.SelectionSession.LoupeHiddenChanged = hidden =>
        {
            _state.LoupeHidden = hidden;
            _state.Save();
        };
        Output.RecentWindow.RunCommand = RunFromWindow;
        Output.RecentWindow.Shortcut = action => MenuCommands.Shortcut(_settings, action);
        _tray = new TrayIcon(_settings);
        _tray.CommandRequested += HandleCommand;
        _controller = new CaptureController(_settings, _state, _tray);
        _hotkeys = new HotkeyService();
        _hotkeys.Pressed += RunAction;
        RegisterHotkeys(alwaysWarn: firstRun);
        if (settingsProblem is not null)
            _tray.ShowError("Configurações com defeito", settingsProblem);
        else if (_settings.CloseActionChanged)
            _tray.ShowInfo("Fechar o editor agora também salva a captura",
                "O arquivo fica como você editou, com o que você escondeu. Para voltar a só copiar: Configurações → Ao fechar o editor de uma captura.");
        _explorerSpace = new Preview.ExplorerSpace { Enabled = _settings.ExplorerPreview };
        // Nada de persistência sozinho ao abrir (a heurística dos antivírus olha justamente isso): o início com
        // o Windows só segue o atalho que existe, e o "Enviar para" é criado pelo instalador e pelo publicar.ps1.
        if (Autostart.IsInstalledCopy)
        {
            _settings.StartWithWindows = Autostart.IsOn;
            FileAssociations.Register(Environment.ProcessPath!);
        }

        StartUpdateChecks();

        _instance.CommandReceived += cmd => Dispatcher.InvokeAsync(() => HandleCommand(cmd));
        _instance.StartListening();

        var startup = DateTime.Now - Process.GetCurrentProcess().StartTime;
        Log.Info($"Pronto em {startup.TotalMilliseconds:0} ms, {Environment.WorkingSet / 1024 / 1024} MB de memória");

        if (command is not null)
            HandleCommand(command);
        else if (firstRun)
            _tray.ShowInfo($"O {AppInfo.Name} está na bandeja", "Ctrl+Shift+2 seleciona uma área; Ctrl+Shift+1 captura a tela inteira. Clique no ícone para ver as capturas recentes; com o botão direito, o menu.");
        Dispatcher.InvokeAsync(WarmUp, DispatcherPriority.ApplicationIdle);
        Task.Run(() => Output.TempCaptures.Clean(Output.TempCaptures.Folder, DateTime.UtcNow));
    }

    /// <summary>
    /// A primeira janela WPF inicializa a renderização e carrega as fontes (~150 ms). Uma janela
    /// fora da tela faz isso logo no início, e a primeira seleção abre tão rápido quanto as outras.
    /// </summary>
    private static void WarmUp()
    {
        var window = new Window
        {
            Width = 1,
            Height = 1,
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = new System.Windows.Controls.TextBlock { Text = AppInfo.Name, FontFamily = new System.Windows.Media.FontFamily("Segoe UI") },
        };
        window.ContentRendered += (_, _) => window.Close();
        window.Show();
    }

    /// <summary>
    /// Fecha as janelas do jeito normal antes de encerrar. O <see cref="Application.Shutdown()"/> fecha todas
    /// ignorando o Cancelar do Closing: quem respondia "Cancelar" à pergunta de salvar do editor (ou tinha o
    /// "Salvar" falhando) perdia a edição ao escolher Sair, no publicar.ps1 e no desinstalador.
    /// False = alguma janela continua aberta, e o app também.
    /// </summary>
    private bool CloseWindowsForExit()
    {
        // Com uma pergunta ou um diálogo de arquivo aberto, a pessoa ainda está respondendo: fechar a janela
        // por baixo abriria uma segunda pergunta. Quem pediu para sair tenta de novo depois.
        if (System.Windows.Interop.ComponentDispatcher.IsThreadModal)
        {
            Log.Info("Encerramento adiado: há uma pergunta aberta");
            _tray?.ShowInfo("Há uma pergunta aberta", $"Responda à pergunta do {AppInfo.Name} e peça para sair de novo.");
            return false;
        }
        // A gravação só termina pelo painel (ou pelo atalho): sair no meio perderia o arquivo.
        if (Recording.ScreenRecording.Current is not null)
        {
            Log.Info("Encerramento adiado: há uma gravação em andamento");
            _tray?.ShowInfo("Há uma gravação em andamento", $"Pare a gravação e peça para o {AppInfo.Name} sair de novo.");
            return false;
        }
        // As do desenho na tela não perguntam nada e fecham no OnExit; fechadas aqui, sumiriam se o app ficasse.
        foreach (var window in Windows.OfType<Window>().Where(w => w is not Ink.InkWindow).ToList())
        {
            try
            {
                window.Close();
            }
            catch (InvalidOperationException)
            {
                // Já está fechando, com a própria pergunta aberta: continua na lista e o app fica.
            }
        }
        var open = Windows.OfType<Window>().Where(w => w is not Ink.InkWindow).Select(w => w.Title).ToList();
        if (open.Count == 0)
            return true;
        Log.Info($"Encerramento cancelado: continua aberta {string.Join(", ", open)}");
        return false;
    }

    /// <summary>
    /// Sair do Windows ou desligar: o WPF encerraria fechando as janelas sem respeitar o Cancelar. Fecha antes
    /// do jeito normal (o editor pergunta se salva); se uma ficar aberta, pede para o Windows esperar, como o
    /// Bloco de Notas faz.
    /// </summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (e.Cancel || _instance is not { IsFirst: true })
            return;
        EditorWindow.EndingSession = true; // a cópia ao fechar não basta: a área de transferência some junto
        if (!CloseWindowsForExit())
        {
            e.Cancel = true;
            EditorWindow.EndingSession = false;
            return;
        }
        EditSessions.Flush(TimeSpan.FromSeconds(5)); // o Windows pode encerrar o processo logo depois
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // As edições das janelas que acabaram de fechar ainda podem estar sendo gravadas.
        if (!EditSessions.Flush(TimeSpan.FromSeconds(10)))
            Log.Warn("Encerrando antes de terminar de guardar as edições do editor");
        _hotkeys?.Dispose();
        _explorerSpace?.Dispose();
        _ink?.Dispose();
        _tray?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void HandleCommand(string command)
    {
        Log.Info($"Comando: {command.Replace('\t', ' ')}");
        var parts = command.Split('\t', 2);
        var name = parts[0].Replace("-", "").ToLowerInvariant();
        var argument = parts.Length > 1 ? parts[1] : null;
        if (name == "full")
            name = "fullscreen";
        if (TryParseAction(name, out var action))
        {
            RunAction(action);
            return;
        }

        switch (name)
        {
            case "edit" when argument is not null:
                OpenEditor(argument);
                break;
            case "open":
                AskAndOpen();
                break;
            case "board":
                Board.BoardWindow.Open(argument);
                break;
            case "batch":
                Batch.BatchWindow.Open(argument?.Split('\t', StringSplitOptions.RemoveEmptyEntries) ?? []);
                break;
            case "folder":
                Directory.CreateDirectory(_settings.SaveFolder);
                OpenPath(_settings.SaveFolder);
                break;
            case "recent":
                Output.RecentWindow.Open(_settings.SaveFolder);
                break;
            case "settings":
                // Editado à mão desde a última leitura (o botão "Configurações (JSON)" abre o Bloco de Notas):
                // relê antes, senão a janela mostraria as opções velhas e as gravaria por cima a cada mudança.
                if (SettingsStamp() != _settingsStamp)
                    ReloadSettings();
                SettingsWindow.Open(_settings, new SettingsHost(ApplySettings, () => _hotkeys!.UnregisterAll(),
                    Autostart.IsInstalledCopy, OpenInNotepad, Output.CaptureOutput.OpenFolder,
                    _updates, () => OpenPath(UpdateCheck.DownloadPage)));
                break;
            case "update":
                OpenPath(UpdateCheck.DownloadPage);
                break;
            case "reload":
                ReloadSettings();
                break;
            case "log":
                OpenInNotepad(AppPaths.LogFile);
                break;
            case "autostart":
                _settings.StartWithWindows = !_settings.StartWithWindows;
                _settings.Save();
                RememberSettings();
                ApplyAutostart();
                break;
            case "show" or "ping":
                _tray!.ShowInfo($"O {AppInfo.Name} já está aberto", "Ele fica na bandeja, perto do relógio.");
                break;
            case "quit" or "exit":
                if (!CloseWindowsForExit())
                    break;
                Log.Info("Encerrando");
                Shutdown();
                break;
            case "uninstall":
                // O desinstalador de outra pasta (outra cópia, ou um teste) não mexe nesta.
                if (!string.Equals(argument, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Info($"Desinstalação de outra cópia ({argument}); esta continua aberta");
                    break;
                }
                Unregister(Environment.ProcessPath!);
                if (!CloseWindowsForExit())
                    break;
                Log.Info("Encerrando para a desinstalação");
                Shutdown();
                break;
            default:
                Log.Warn($"Comando desconhecido: {command}");
                break;
        }
    }

    /// <summary>
    /// Pedido do desinstalador (<c>Visor.exe uninstall</c>). Se a cópia desta pasta está aberta, ela desfaz
    /// os registros e fecha, e este processo espera ela sair para os arquivos ficarem livres; sem nenhuma
    /// aberta, este processo faz isso sozinho, sem abrir a bandeja. Uma cópia de outra pasta não é tocada.
    /// </summary>
    private void Uninstall()
    {
        var exe = Environment.ProcessPath!;
        if (_instance!.IsFirst)
        {
            Unregister(exe);
        }
        else
        {
            var same = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))
                .Where(p => p.Id != Environment.ProcessId && IsRunning(p, exe)).ToList();
            _instance.SendToFirst($"uninstall\t{exe}");
            // A aberta é de outra pasta (a de desenvolvimento) e não mexe nos registros desta: desfaz aqui mesmo,
            // senão o "Abrir com", o "Enviar para" e o início com o Windows ficavam apontando para o .exe apagado.
            if (same.Count == 0)
                Unregister(exe);
            foreach (var process in same)
                process.WaitForExit(30_000);
        }
        Shutdown(0);
    }

    private static bool IsRunning(Process process, string exe)
    {
        try
        {
            return string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false; // já saiu, ou não dá para ler
        }
    }

    /// <summary>Desfaz só o que aponta para esta cópia: o "Abrir com", o "Enviar para" e o início com o Windows.</summary>
    private static void Unregister(string exe)
    {
        Log.Info($"Desinstalação: desfazendo os registros de {exe}");
        FileAssociations.Unregister(exe);
        Autostart.Remove(exe);
        SendTo.Remove(exe);
    }

    /// <summary>
    /// A lateral das capturas recentes. As capturas vão para o controlador e a janela espera elas
    /// terminarem para voltar (como no ShareX); o resto é o mesmo comando da bandeja.
    /// </summary>
    private Task RunFromWindow(string command)
    {
        if (TryParseAction(command, out var action) && action is not (CaptureAction.Paste or CaptureAction.EditLast or CaptureAction.DrawToggle or CaptureAction.DrawClear))
            return _controller!.RunAsync(action);
        HandleCommand(command);
        return Task.CompletedTask;
    }

    /// <summary>Nome de ação vindo do settings.json ou da linha de comando ("area", "repeatArea"...).</summary>
    private static bool TryParseAction(string name, out CaptureAction action) =>
        Enum.TryParse(name, ignoreCase: true, out action) && Enum.IsDefined(action) && char.IsLetter(name[0]);

    /// <summary>Atalho, bandeja ou linha de comando: as capturas vão para o controlador; abrir imagens fica aqui.</summary>
    private void RunAction(CaptureAction action)
    {
        switch (action)
        {
            case CaptureAction.Paste:
                if (ImageFiles.FromClipboard() is { } image)
                    EditorWindow.Open(image, null);
                else
                    _tray!.ShowInfo("Nada para abrir", "A área de transferência não tem imagem.");
                break;
            case CaptureAction.EditLast:
                if (Output.CaptureOutput.Latest(_settings.SaveFolder) is { } latest)
                    OpenEditor(latest);
                else
                    _tray!.ShowInfo("Nenhuma captura ainda", $"Não há imagens em {_settings.SaveFolder}.");
                break;
            case CaptureAction.DrawToggle:
                if (!_ink!.Toggle())
                {
                    _tray!.ShowInfo("Desenho na tela", "Com um jogo em tela cheia, o desenho não liga.");
                }
                else if (_ink.Active && !_state.InkHelpShown)
                {
                    // Uma vez só: o ponteiro de ponto colorido já diz que o modo está ligado.
                    _tray!.ShowInfo("Modo de desenho ligado", DrawHelp());
                    _state.InkHelpShown = true;
                    _state.Save();
                }
                break;
            case CaptureAction.DrawClear:
                _ink?.Clear();
                break;
            default:
                _controller!.Run(action);
                break;
        }
    }

    /// <summary>Como usar o modo de desenho, com o atalho dele das configurações.</summary>
    private string DrawHelp()
    {
        var toggle = MenuCommands.Shortcut(_settings, "drawToggle");
        return "Arraste para riscar. Esc apaga tudo, Ctrl+Z desfaz, 1 a 6 trocam a cor e a roda, a espessura. "
            + (toggle is null ? "O clique direito sai do modo." : $"{toggle} ou o clique direito saem do modo; o desenho fica.");
    }

    /// <summary>
    /// A cor ou a espessura trocada no modo de desenho (1 a 6, a roda) vai para o settings.json um segundo depois da
    /// última troca, para a roda não regravar o arquivo a cada passo.
    /// </summary>
    private void SaveInkStyleSoon()
    {
        _settings.LiveDrawColor = _ink!.ColorIndex;
        _settings.LiveDrawSize = _ink.Size;
        if (_inkSave is null)
        {
            _inkSave = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _inkSave.Tick += (_, _) =>
            {
                _inkSave.Stop();
                if (_settings.ToJson() == _appliedJson)
                    return;
                _settings.Save();
                RememberSettings();
            };
        }
        _inkSave.Stop();
        _inkSave.Start();
    }

    /// <summary>O que o editor, o OCR dele e a miniatura leem das configurações (eles não conhecem o App).</summary>
    private void ApplyEditorSettings()
    {
        Output.CaptureOutput.Extension = _settings.CaptureExtension();
        Output.CaptureOutput.JpegQuality = _settings.JpegQuality;
        Output.CaptureOutput.NameTemplate = _settings.FileName;
        Output.CaptureFolders.Monthly = _settings.MonthFolders;
        Output.RecentWindow.DelaySeconds = _settings.DelaySeconds;
        EditorWindow.SaveFolder = _settings.SaveFolder;
        Board.BoardWindow.Folder = Path.Combine(_settings.SaveFolder, "Quadros");
        EditorWindow.CloseAction = _settings.EditorClose;
        EditorWindow.JoinOcrLines = _settings.OcrJoinLines;
        EditorWindow.OcrLanguage = _settings.OcrDictionary();
        EditorWindow.ToolShortcuts = _settings.ToolKeys;
        EditorCanvas.PenSmoothing = _settings.PenSmoothing;
        if (_ink is not null)
        {
            _ink.ColorIndex = _settings.LiveDrawColor;
            _ink.Size = _settings.LiveDrawSize;
            _ink.FadeSeconds = _settings.LiveDrawFade;
        }
        Selection.SelectionSession.SmartAreas = _settings.SmartSelection;
        if (_explorerSpace is not null)
            _explorerSpace.Enabled = _settings.ExplorerPreview;
        // Busca pelo texto das capturas; desligada, o que foi lido é apagado.
        Output.CaptureTextIndex.Language = _settings.OcrDictionary();
        Output.CaptureTextIndex.Use(_settings.SearchCaptureText, Path.Combine(AppPaths.DataDir, "texto-capturas.json"), _settings.SaveFolder);
        // Reabrir capturas com as anotações editáveis; desligado, as edições guardadas são apagadas.
        var edits = Path.Combine(AppPaths.DataDir, "edicoes");
        EditSessions.Folder = _settings.KeepEdits ? edits : null;
        if (!_settings.KeepEdits)
            EditSessions.Clear(edits);
    }

    private static System.Windows.Media.Color? ParseColor(string? hex)
    {
        try
        {
            return hex is { Length: 7 } && hex[0] == '#' ? (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <param name="quiet">Sem aviso na bandeja (a janela de configurações mostra os recusados ela mesma).</param>
    /// <returns>Os atalhos que não deu para usar.</returns>
    private List<string> RegisterHotkeys(bool alwaysWarn, bool quiet = false)
    {
        var failed = new List<string>();
        foreach (var (name, keys) in _settings.Hotkeys)
        {
            if (!TryParseAction(name, out var action))
            {
                Log.Warn($"Ação desconhecida em settings.json: {name}");
                continue;
            }
            foreach (var text in keys)
            {
                if (!Hotkey.TryParse(text, out var hotkey))
                {
                    Log.Warn($"Atalho inválido em settings.json: {text}");
                    failed.Add(text);
                }
                else if (!_hotkeys!.Register(hotkey, action))
                {
                    failed.Add(text);
                }
            }
        }

        // Avisa uma vez por conjunto de atalhos indisponíveis (ex.: PrtSc com o ShareX aberto), não a cada início.
        var warning = string.Join(", ", failed);
        if (!quiet && failed.Count > 0 && (alwaysWarn || warning != _state.HotkeyWarning))
            _tray!.ShowError("Atalho indisponível", $"Não deu para usar: {warning}. Outro programa já usa; troque em Configurações.");
        if (warning != _state.HotkeyWarning)
        {
            _state.HotkeyWarning = warning;
            _state.Save();
        }
        return failed;
    }

    /// <summary>A janela de configurações mudou algo: grava e aplica tudo na hora.</summary>
    private IReadOnlyCollection<string> ApplySettings(AppSettings settings)
    {
        _settings = settings;
        // Só grava o que mudou: abrir a janela (que aplica tudo para mostrar os atalhos recusados) regravava o
        // settings.json, por cima do que foi editado à mão ou do arquivo com defeito guardado para corrigir.
        if (settings.ToJson() != _appliedJson)
        {
            settings.Save();
            RememberSettings();
        }
        ApplyEditorSettings();
        _controller!.Settings = settings;
        _tray!.UpdateShortcuts(settings);
        ShowUpdate();
        _hotkeys!.UnregisterAll();
        var refused = RegisterHotkeys(alwaysWarn: false, quiet: true);
        ApplyAutostart();
        return refused;
    }

    /// <summary>
    /// O aviso de versão nova. O que já se sabe (state.json) aparece no menu ao abrir; a pergunta ao GitHub é uma por
    /// dia, a primeira um minuto depois de abrir, e só na cópia instalada. O relógio bate de hora em hora porque o PC
    /// dorme e pode estar sem internet na hora certa.
    /// </summary>
    private void StartUpdateChecks()
    {
        _updates = new UpdateCheck(_state, _state.Save);
        _updates.Checked += ShowUpdate;
        ShowUpdate();
        if (!Autostart.IsInstalledCopy)
            return;
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            if (_settings.NotifyUpdates && _updates.IsDue(DateTime.UtcNow))
                await _updates.CheckAsync();
            NotifyUpdate();
        };
        _updateTimer.Start();
    }

    /// <summary>O item do menu da bandeja e o da lateral das recentes, enquanto houver versão nova.</summary>
    private void ShowUpdate()
    {
        var version = _settings.NotifyUpdates ? _updates!.Available : null;
        _tray!.SetUpdate(version);
        Output.RecentWindow.UpdateVersion = version;
    }

    /// <summary>O balão, uma vez por versão. No meio de um jogo ou de uma gravação (sairia nela), espera a próxima hora.</summary>
    private void NotifyUpdate()
    {
        if (!_settings.NotifyUpdates || !_updates!.ShouldNotify
            || Recording.ScreenRecording.Current is not null || Capture.DisplayState.IsFullScreenGame())
            return;
        _tray!.NotifyUpdate(_updates.Available!, _updates.Current);
        _updates.MarkNotified();
    }

    private void OpenEditor(string path)
    {
        if (Board.BoardFile.IsBoard(path))
        {
            Board.BoardWindow.Open(path); // "Abrir com" ou dois cliques num .quadro
            return;
        }
        if (!ImageFiles.IsImage(path))
        {
            // O "Abrir com" do Windows oferece o Visor até para arquivos que não são imagem.
            Log.Warn($"Não é imagem, não abri: {path}");
            _tray!.ShowInfo($"O {AppInfo.Name} só abre imagens",
                $"{Path.GetFileName(path)} não é uma imagem. Para escolher outro programa: clique direito no arquivo → Abrir com.");
            return;
        }
        try
        {
            EditorWindow.OpenFile(path);
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui abrir {path} no editor", ex);
            _tray!.ShowError("Não deu para abrir a imagem", ex.Message);
        }
    }

    private void AskAndOpen()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Abrir imagem no {AppInfo.Name}",
            Filter = ImageFiles.OpenFilter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog() == true)
            OpenEditor(dialog.FileName);
    }

    private void ReloadSettings()
    {
        SettingsWindow.CloseIfOpen();
        _settings = AppSettings.Load(out _, out var problem);
        RememberSettings();
        ApplyEditorSettings();
        _controller!.Settings = _settings;
        _tray!.UpdateShortcuts(_settings);
        ShowUpdate();
        _hotkeys!.UnregisterAll();
        RegisterHotkeys(alwaysWarn: true);
        ApplyAutostart();
        if (problem is not null)
            _tray.ShowError("Configurações com defeito", problem);
        else
            _tray.ShowInfo("Configurações recarregadas", "Atalhos, pasta e tempos atualizados.");
    }

    /// <summary>Só mexe no atalho quando a escolha difere do que existe (nunca recria um atalho apagado ao abrir).</summary>
    private void ApplyAutostart()
    {
        if (Autostart.IsInstalledCopy && _settings.StartWithWindows != Autostart.IsOn)
            Autostart.Apply(_settings.StartWithWindows);
    }

    private void RememberSettings()
    {
        _appliedJson = _settings.ToJson();
        _settingsStamp = SettingsStamp();
    }

    private static DateTime? SettingsStamp()
    {
        try
        {
            return File.Exists(AppPaths.SettingsFile) ? File.GetLastWriteTimeUtc(AppPaths.SettingsFile) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void HookUnhandledExceptions()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Erro não tratado na interface", args.Exception);
            _tray?.ShowError("Erro inesperado", args.Exception.Message);
            args.Handled = true; // mantém o app vivo na bandeja
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Erro fatal", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Erro em tarefa de fundo", args.Exception);
            args.SetObserved();
        };
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui abrir {path}", ex);
        }
    }

    /// <summary>
    /// Arquivos de texto do app vão direto para o Bloco de Notas: abrir pelo tipo (.json) deixava o
    /// Windows oferecer o próprio Visor, que só abre imagens.
    /// </summary>
    private static void OpenInNotepad(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui abrir {path} no Bloco de Notas", ex);
        }
    }
}
