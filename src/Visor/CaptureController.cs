using System.Diagnostics;
using System.Runtime;
using System.Windows;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Infrastructure;
using Visor.Output;
using Visor.Native;
using Visor.Recognition;
using Visor.Recording;
using Visor.Scrolling;
using Visor.Selection;
using Visor.Settings;
using Visor.Tray;

namespace Visor;

internal enum CaptureAction
{
    Area,
    FullScreen,
    RepeatArea,
    AreaDelayed,
    FullScreenDelayed,
    Ocr,
    OcrTable,
    ColorPicker,
    Measure,
    PinArea,
    ScrollCapture,
    ActiveWindow,
    RecordGif,
    RecordVideo,

    // Não são capturas, mas também têm atalho global: o App cuida delas.
    Paste,
    EditLast,
    DrawToggle,
    DrawClear,
}

/// <summary>Executa as capturas pedidas por atalho, bandeja ou linha de comando.</summary>
internal sealed class CaptureController(AppSettings settings, AppState state, TrayIcon tray)
{
    private bool _busy;

    /// <summary>Há uma captura, uma leitura de texto ou uma gravação em andamento.</summary>
    public bool Busy => _busy;
    private bool _hdrWarned;
    private string? _program; // o programa da frente quando a captura começou (o {programa} do nome do arquivo)

    public AppSettings Settings { get; set; } = settings;

    public void Run(CaptureAction action) => _ = RunAsync(action);

    /// <summary>A captura inteira (seleção, entrega); termina junto com ela. Os erros ficam aqui dentro (log e aviso).</summary>
    public async Task RunAsync(CaptureAction action)
    {
        if (_busy)
        {
            // O atalho da rolagem de novo, com ela em andamento, conclui.
            if (action == CaptureAction.ScrollCapture && ScrollCaptureSession.Current is { } scrolling)
                scrolling.Finish();
            // O atalho de uma gravação (qualquer uma das duas), com a gravação em andamento, para e salva.
            else if (action is CaptureAction.RecordGif or CaptureAction.RecordVideo && ScreenRecording.Current is { } recording)
                recording.Stop();
            else
                Log.Info($"{action} ignorado: outra captura em andamento");
            return;
        }
        _busy = true;
        try
        {
            // O modo de desenho na tela sai antes de qualquer captura (os riscos ficam e saem na imagem): ligado, ele
            // tem o Esc (que cancela a seleção e a rolagem) e a janela dele pegaria o encaixe da seleção.
            Ink.ScreenInk.Current?.SetActive(false);
            RememberProgram();
            WarnIfHdr();
            if (DisplayState.IsFullScreenGame())
            {
                // Jogo em tela cheia exclusiva: qualquer janela por cima (seleção, miniatura) tiraria
                // o jogo da tela cheia. Captura a tela inteira direto e só faz um som.
                Log.Info($"{action} com jogo em tela cheia: capturando a tela inteira direto");
                await CaptureFullScreenAsync(quiet: true);
                return;
            }
            switch (action)
            {
                case CaptureAction.FullScreen:
                    await CaptureFullScreenAsync();
                    break;
                case CaptureAction.Area:
                    await CaptureAreaAsync();
                    break;
                case CaptureAction.RepeatArea:
                    await RepeatAreaAsync();
                    break;
                case CaptureAction.FullScreenDelayed:
                    await CountdownWindow.RunAsync(Settings.DelaySeconds);
                    RememberProgram(); // a espera serve para abrir outra coisa
                    await CaptureFullScreenAsync();
                    break;
                case CaptureAction.AreaDelayed:
                    await CountdownWindow.RunAsync(Settings.DelaySeconds);
                    RememberProgram();
                    await CaptureAreaAsync();
                    break;
                case CaptureAction.Ocr:
                    await CopyTextAsync(table: false);
                    break;
                case CaptureAction.OcrTable:
                    await CopyTextAsync(table: true);
                    break;
                case CaptureAction.ColorPicker:
                    if (await SelectAsync(SelectionMode.Color) is { } picked)
                        HandleQuickResult(picked.Result);
                    break;
                case CaptureAction.Measure:
                    if (await SelectAsync(SelectionMode.Measure) is { } measured)
                        HandleQuickResult(measured.Result);
                    break;
                case CaptureAction.PinArea:
                    await PinAreaAsync();
                    break;
                case CaptureAction.ScrollCapture:
                    await ScrollCaptureAsync();
                    break;
                case CaptureAction.ActiveWindow:
                    await CaptureActiveWindowAsync();
                    break;
                case CaptureAction.RecordGif:
                    await RecordAsync(RecordingFormat.Gif);
                    break;
                case CaptureAction.RecordVideo:
                    await RecordAsync(RecordingFormat.Mp4);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Falha na captura ({action})", ex);
            tray.ShowError("Falha na captura", ex.Message);
        }
        finally
        {
            _busy = false;
            ReleaseMemorySoon();
        }
    }

    /// <summary>
    /// Cada captura passa por imagens de ~15 MB por monitor, que vão para o heap de objetos
    /// grandes. Sem uma coleta, o app parado na bandeja segura centenas de MB por muito tempo.
    /// </summary>
    private async void ReleaseMemorySoon()
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        if (_busy)
            return;
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        await Task.Run(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers(); // libera também a memória nativa das imagens do WPF
            GC.Collect();
        });
    }

    /// <summary>
    /// O programa da frente agora, antes da seleção cobrir a tela (null se não der para saber). Só quando o nome do
    /// arquivo usa {programa}: abrir o processo da janela da frente a cada captura, sem precisar, é o que um programa
    /// espião faz (anotar o app aberto junto com cada print), e a heurística dos antivírus pesa isso.
    /// </summary>
    private void RememberProgram()
    {
        _program = null;
        if (Settings.FileName?.Contains("{programa}", StringComparison.OrdinalIgnoreCase) != true)
            return;
        try
        {
            _program = WindowList.ProgramName(NativeMethods.GetForegroundWindow());
        }
        catch (Exception ex)
        {
            _program = null;
            Log.Warn($"Não deu para saber o programa da frente: {ex.Message}");
        }
    }

    /// <summary>Uma vez por execução: com HDR ligado, a captura por GDI pode sair com cores lavadas.</summary>
    private void WarnIfHdr()
    {
        if (_hdrWarned || !DisplayState.IsHdrEnabled())
            return;
        _hdrWarned = true;
        Log.Warn("HDR ligado: a captura sai em SDR e as cores podem ficar lavadas");
        tray.ShowError("HDR ligado", "As capturas podem sair com cores lavadas. Desligue o HDR em Configurações > Tela para prints fiéis.");
    }

    private async Task CaptureFullScreenAsync(bool quiet = false)
    {
        var clock = Stopwatch.StartNew();
        var snapshot = ScreenSnapshot.Take(includeWindows: false);
        // Com vários monitores, só o do mouse (como no Shottr 1.10), a não ser que as configurações peçam todos.
        var (x, y) = Displays.CursorPosition();
        var area = Displays.FullScreenArea(snapshot.Monitors, snapshot.Bounds, x, y, Settings.FullScreenAllMonitors);
        await DeliverAsync(snapshot.Crop(area), area, "Tela inteira", clock, quiet, snapshot.PointerIn(area));
    }

    /// <summary>
    /// A janela em primeiro plano, pela borda real (sem a sombra invisível). Pela bandeja,
    /// a janela da frente é a barra de tarefas; o uso pensado é pelo atalho.
    /// </summary>
    private async Task CaptureActiveWindowAsync()
    {
        var clock = Stopwatch.StartNew();
        var snapshot = ScreenSnapshot.Take(includeWindows: false);
        var area = WindowList.Bounds(NativeMethods.GetForegroundWindow())?.Intersect(snapshot.Bounds) ?? default;
        if (area.IsEmpty)
        {
            var (x, y) = Displays.CursorPosition();
            area = Displays.At(snapshot.Monitors, x, y).Bounds;
        }
        await DeliverAsync(snapshot.Crop(area), area, "Janela", clock, pointer: snapshot.PointerIn(area));
    }

    /// <summary>Captura com rolagem: seleciona a região, depois rola (à mão ou sozinho) e costura.</summary>
    private async Task ScrollCaptureAsync()
    {
        const string hint = "Clique na página para pegar só ela, ou arraste a área que rola   ·   Esc: cancelar";
        if (await SelectAsync(SelectionMode.Area, hint, scrollAreas: true) is not (var snapshot, var result) || HandleQuickResult(result))
            return;
        var region = result.Area.Intersect(snapshot.Bounds);
        if (region.Width < 60 || region.Height < 60)
        {
            tray.ShowInfo("Área pequena demais", "Para a captura com rolagem, selecione pelo menos 60 × 60 px.");
            return;
        }
        await Task.Delay(150); // a seleção some da tela antes do primeiro quadro
        // O lugar na tela (para a miniatura e o "fixar" no lugar original) começa depois das laterais cortadas.
        if (await ScrollCaptureSession.RunAsync(region) is { } scrolled)
            await DeliverAsync(scrolled.Image, new PixelRect(region.X + scrolled.Left, region.Y, scrolled.Image.PixelWidth, scrolled.Image.PixelHeight),
                "Rolagem", Stopwatch.StartNew());
    }

    /// <summary>
    /// Gravar a tela: seleciona a área e grava até Parar (no painel, ou o atalho de novo). O arquivo vai para a pasta
    /// das capturas (com o nome do modelo), a área de transferência recebe o arquivo (colar num chat manda o GIF
    /// animado ou o vídeo) e a miniatura mostra o primeiro quadro.
    /// </summary>
    private async Task RecordAsync(RecordingFormat format)
    {
        var what = format == RecordingFormat.Gif ? "o GIF" : Settings.RecordSound || Settings.RecordMicrophone ? "o vídeo com som" : "o vídeo";
        var hint = $"Selecione a área para gravar {what}   ·   Clique: janela   ·   Enter: tela   ·   Esc: cancelar";
        if (await SelectAsync(SelectionMode.Area, hint) is not (var snapshot, var result) || HandleQuickResult(result))
            return;
        var region = result.Area.Intersect(snapshot.Bounds);
        if (region.Width < 16 || region.Height < 16)
        {
            tray.ShowInfo("Área pequena demais", "Para gravar, selecione pelo menos 16 × 16 px.");
            return;
        }
        await Task.Delay(150); // a seleção some da tela antes do primeiro quadro

        var settings = Settings;
        // Com "salvar em arquivo" desligado, a gravação vai para a pasta temporária (arrastar e colar precisam de um arquivo).
        var folder = settings.SaveToFile
            ? CaptureFolders.For(settings.SaveFolder, DateTime.Now, settings.MonthFolders)
            : TempCaptures.Folder;
        var fps = format == RecordingFormat.Gif ? settings.RecordGifFps : settings.RecordVideoFps;
        var options = new RecordingOptions(format, fps, settings.RecordCursor, folder, CaptureOutput.NewName(_program), settings.RecordSound, settings.RecordMicrophone);
        if (await ScreenRecording.RunAsync(region, options) is not { } recording)
            return;

        string? copyProblem = null;
        if (settings.CopyToClipboard)
        {
            try
            {
                NativeClipboard.SetFiles([recording.Path]);
            }
            catch (Exception ex)
            {
                Log.Error("Falha ao copiar a gravação", ex);
                copyProblem = "A área de transferência estava ocupada por outro programa.";
            }
        }
        var caption = $"{(format == RecordingFormat.Gif ? "GIF" : "MP4")} · {RecordingPanel.Format(recording.Duration)} · {RecordingPanel.Size(recording.Bytes)}";
        if (settings.ThumbnailSeconds > 0)
            ThumbnailWindow.ShowForRecording(recording.Poster, recording.Path, caption, region, settings.KeepThumbnail ? null : settings.ThumbnailSeconds, Displays.AtCursor());
        else
            System.Media.SystemSounds.Asterisk.Play();
        if (copyProblem is not null)
            tray.ShowError("A gravação não foi copiada", $"{copyProblem} O arquivo está em {recording.Path}.");
        else if (recording.SoundProblem is { } problem)
            tray.ShowError(recording.HasSound ? "Faltou parte do som na gravação" : "A gravação saiu sem som", problem);
    }

    /// <summary>Congela a tela e abre a seleção; null se cancelada.</summary>
    private static async Task<(ScreenSnapshot Snapshot, SelectionResult Result)?> SelectAsync(SelectionMode mode, string? hint = null, bool scrollAreas = false, bool? table = null)
    {
        var clock = Stopwatch.StartNew();
        var snapshot = ScreenSnapshot.Take(includeWindows: mode == SelectionMode.Area, scrollAreas);
        Log.Info($"Tela congelada em {clock.ElapsedMilliseconds} ms");
        var result = await SelectionSession.RunAsync(snapshot, clock, mode, hint, smart: !scrollAreas, table);
        if (result is null)
        {
            Log.Info("Seleção cancelada");
            return null;
        }
        return (snapshot, result);
    }

    /// <summary>Cor (conta-gotas ou tecla C) ou medida (régua): vai como texto para a área de transferência.</summary>
    private bool HandleQuickResult(SelectionResult result)
    {
        if (result.Color is uint color)
        {
            var hex = $"#{color:X6}";
            if (!ClipboardText.Copy(hex))
                return true;
            Log.Info($"Cor {hex} copiada");
            tray.ShowInfo("Cor copiada", $"{hex}  ·  rgb({color >> 16 & 0xFF}, {color >> 8 & 0xFF}, {color & 0xFF})");
            return true;
        }
        if (result.Measurement is { } measurement)
        {
            var text = $"{measurement.Width} × {measurement.Height}";
            if (!ClipboardText.Copy(text))
                return true;
            Log.Info($"Medida {text} copiada");
            tray.ShowInfo("Medida copiada", $"{text} px");
            return true;
        }
        return false;
    }

    private async Task CaptureAreaAsync()
    {
        if (await SelectAsync(SelectionMode.Area) is not (var snapshot, var result) || HandleQuickResult(result))
            return;
        var area = result.Area.Intersect(snapshot.Bounds);
        state.LastArea = area;
        state.Save();
        await DeliverAsync(snapshot.Crop(area), area, "Área", Stopwatch.StartNew(), pointer: snapshot.PointerIn(area));
    }

    /// <summary>
    /// OCR de uma área: o texto (ou o conteúdo de um QR code) vai para a área de transferência. Como tabela, com as
    /// colunas separadas, para colar em células; T na seleção troca entre os dois.
    /// </summary>
    private async Task CopyTextAsync(bool table)
    {
        if (await SelectAsync(SelectionMode.Area, table: table) is not (var snapshot, var result) || HandleQuickResult(result))
            return;
        var clock = Stopwatch.StartNew();
        var image = snapshot.Crop(result.Area.Intersect(snapshot.Bounds));
        if (result.AsTable)
        {
            await CopyTableAsync(image, clock);
            return;
        }
        var code = await Task.Run(() => TextRecognition.ReadCode(image));
        var text = code ?? await TextRecognition.RecognizeAsync(image, Settings.OcrJoinLines, Settings.OcrDictionary());
        Log.Info($"OCR de {image.PixelWidth}x{image.PixelHeight}: {(code is not null ? "código" : "texto")} com {text.Length} caracteres em {clock.ElapsedMilliseconds} ms");
        if (string.IsNullOrWhiteSpace(text))
        {
            tray.ShowInfo("Nenhum texto encontrado", "Tente uma área maior ou com mais contraste.");
            return;
        }
        if (!ClipboardText.Copy(text))
            return;
        var preview = text.Length > 180 ? text[..179] + "…" : text;
        tray.ShowInfo(code is not null ? "Código QR copiado" : "Texto copiado", preview);
    }

    private async Task CopyTableAsync(BitmapSource image, Stopwatch clock)
    {
        var table = await TextRecognition.RecognizeTableAsync(image, Settings.OcrDictionary());
        Log.Info($"OCR em tabela de {image.PixelWidth}x{image.PixelHeight}: {table.Rows.Count} linhas × {table.Columns} colunas em {clock.ElapsedMilliseconds} ms");
        if (table.Rows.Count == 0)
        {
            tray.ShowInfo("Nenhum texto encontrado", "Tente uma área maior ou com mais contraste.");
            return;
        }
        if (table.IsTable ? !ClipboardText.Copy(table) : !ClipboardText.Copy(table.ToText()))
            return;
        if (table.IsTable)
            tray.ShowInfo("Tabela copiada", $"{table.Rows.Count} linhas × {table.Columns} colunas. Cole no Excel, no Word ou no e-mail.");
        else
            tray.ShowInfo("Copiado como texto", "Não achei colunas nessa área.");
    }

    private async Task PinAreaAsync()
    {
        const string hint = "Selecione a área a fixar na tela   ·   Clique: janela   ·   Esc: cancelar";
        if (await SelectAsync(SelectionMode.Area, hint) is not (var snapshot, var result) || HandleQuickResult(result))
            return;
        var area = result.Area.Intersect(snapshot.Bounds);
        PinWindow.Open(snapshot.Crop(area), area);
    }

    private async Task RepeatAreaAsync()
    {
        var clock = Stopwatch.StartNew();
        var snapshot = ScreenSnapshot.Take(includeWindows: false);
        var area = state.LastArea?.Intersect(snapshot.Bounds) ?? default;
        if (area.IsEmpty)
        {
            // Nunca selecionou nada, ou a área ficou fora da tela (monitor desligado).
            Log.Info("Sem última área válida; abrindo a seleção");
            await CaptureAreaAsync();
            return;
        }
        await DeliverAsync(snapshot.Crop(area), area, "Área repetida", clock, pointer: snapshot.PointerIn(area));
    }

    /// <param name="quiet">Sem miniatura nem editor (jogo em tela cheia): só um som.</param>
    /// <param name="pointer">O ponteiro do mouse na hora do atalho, dentro da captura (posição relativa a ela).</param>
    private async Task DeliverAsync(BitmapSource clean, PixelRect bounds, string label, Stopwatch clock, bool quiet = false, PointerShot? pointer = null)
    {
        var settings = Settings;
        var program = _program;
        // Com a opção ligada, o ponteiro vai junto no arquivo, na área de transferência e na miniatura; o editor
        // recebe a captura sem ele e o ponteiro como anotação (Ctrl+M esconde). Com o jogo em tela cheia, nunca.
        var withPointer = settings.CapturePointer && pointer is not null && !quiet;
        var bitmap = withPointer ? pointer!.DrawOn(clean) : clean;
        var png = await Task.Run(() => CaptureOutput.EncodePng(bitmap));
        // Cada destino falha sozinho: a área de transferência ocupada por outro programa (ou um disco
        // cheio) não pode fazer a captura sumir sem miniatura nem arquivo.
        string? copyProblem = null, saveProblem = null;
        if (settings.CopyToClipboard)
        {
            try
            {
                NativeClipboard.SetImage(bitmap, png);
            }
            catch (Exception ex)
            {
                Log.Error("Falha ao copiar a captura", ex);
                copyProblem = "A área de transferência estava ocupada por outro programa.";
            }
        }
        string? path = null;
        if (settings.SaveToFile)
        {
            var folder = CaptureFolders.For(settings.SaveFolder, DateTime.Now, settings.MonthFolders);
            try
            {
                path = await Task.Run(() => CaptureOutput.SaveFile(bitmap, folder, png, settings.CaptureExtension(), settings.JpegQuality, program));
            }
            catch (Exception ex)
            {
                Log.Error($"Falha ao salvar a captura em {folder}", ex);
                saveProblem = $"Não deu para gravar em {folder}: {ex.Message}";
            }
        }
        Log.Info($"{label} {bounds}: {clock.ElapsedMilliseconds} ms, PNG {png.Length / 1024} KB -> {path ?? "(sem arquivo)"}");
        if (pointer is not null && !quiet)
            RememberPointer(clean, path, pointer, withPointer);

        if (quiet)
            System.Media.SystemSounds.Asterisk.Play();
        else if (settings.OpenEditorAfterCapture)
            EditorWindow.Open(clean, path, pointer, withPointer);
        else if (settings.ThumbnailSeconds > 0)
            ThumbnailWindow.ShowFor(bitmap, png, path, bounds, settings.KeepThumbnail ? null : settings.ThumbnailSeconds, Displays.AtCursor(),
                pointer is null ? null : (clean, pointer, withPointer));
        // "Nada" nas configurações: nem miniatura nem aviso.

        if (copyProblem is null && saveProblem is null)
            return;
        var title = copyProblem is not null && saveProblem is not null ? "A captura não foi copiada nem salva"
            : copyProblem is not null ? "A captura não foi copiada" : "A captura não foi salva";
        var where = quiet ? "" : settings.OpenEditorAfterCapture ? " Ela está aberta no editor." : settings.ThumbnailSeconds > 0 ? " Ela está na miniatura." : "";
        tray.ShowError(title, $"{copyProblem} {saveProblem}".Trim() + where);
    }

    /// <summary>
    /// Para o editor oferecer o ponteiro quando o arquivo for aberto de novo (capturas recentes, Ctrl+Shift+9, ← →).
    /// Sem ele no arquivo, basta lembrar onde ele estava. Com ele no arquivo, a captura sem o ponteiro vira a edição
    /// guardada do arquivo (o ponteiro como anotação): reabrir traz o ponteiro editável, e Ctrl+M esconde.
    /// </summary>
    private static void RememberPointer(BitmapSource clean, string? path, PointerShot pointer, bool inFile)
    {
        if (path is null)
            return;
        try
        {
            if (!inFile)
            {
                PointerShots.Remember(path, pointer);
                return;
            }
            var pixels = ImagePixels.From(clean);
            EditSessions.Remember(path, new EditSnapshot(pixels, [PointerAnnotation.From(pointer)], pixels.Full, null), fileMatches: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"Não deu para guardar o ponteiro de {path}: {ex.Message}");
        }
    }
}
