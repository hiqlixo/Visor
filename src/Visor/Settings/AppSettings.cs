using System.Text.Encodings.Web;
using System.Text.Json;
using Visor.Infrastructure;

namespace Visor.Settings;

/// <summary>
/// Configurações em %LOCALAPPDATA%\Programs\Visor\dados\settings.json. O arquivo é criado com os
/// padrões na primeira execução e pode ser editado à mão (aceita comentários);
/// "Recarregar configurações" na bandeja aplica sem reiniciar.
/// </summary>
internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        // Grava "Ctrl+Shift+2" e acentos como são (o padrão escapa "+" como +).
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string SaveFolder { get; set; } = AppPaths.DefaultSaveFolder;

    /// <summary>
    /// As capturas e gravações vão para uma pasta por mês dentro da <see cref="SaveFolder"/> ("2026-12"; ver
    /// <see cref="Output.CaptureFolders"/>). As que já estavam na raiz ficam lá.
    /// </summary>
    public bool MonthFolders { get; set; } = true;

    public bool SaveToFile { get; set; } = true;

    /// <summary>
    /// Formato dos arquivos das capturas: "png" (sem perda, texto nítido; o padrão) ou "jpg" (bem menor,
    /// melhor para fotos, jogos e vídeos). A área de transferência sempre recebe PNG.
    /// </summary>
    public string CaptureFormat { get; set; } = FormatPng;

    /// <summary>
    /// Modelo do nome dos arquivos das capturas: {data}, {hora}, {ano}, {mes}, {dia} e {programa} (o da frente na
    /// hora da captura) viram o que dizem; o resto fica. O padrão dá "Captura 2026-11-19 14.30.05".
    /// </summary>
    public string FileName { get; set; } = Output.FileNameTemplate.Default;

    /// <summary>A extensão dos arquivos das capturas (método, não propriedade: não vai para o JSON).</summary>
    public string CaptureExtension() => CaptureFormat == FormatJpeg ? ".jpg" : ".png";

    /// <summary>Qualidade dos JPEG das capturas, de 10 a 100 (a janela de configurações oferece 70, 80, 90 e 100).</summary>
    public int JpegQuality { get; set; } = 90;

    public bool CopyToClipboard { get; set; } = true;

    /// <summary>
    /// A captura de tela inteira com mais de um monitor: false (o padrão, como no Shottr 1.10) pega só o monitor
    /// onde está o mouse; true junta todos os monitores numa imagem só (o jeito de antes da versão 1.4).
    /// </summary>
    public bool FullScreenAllMonitors { get; set; }

    /// <summary>
    /// O ponteiro do mouse entra na captura (no arquivo, na área de transferência e na miniatura), como estava na
    /// hora do atalho. Desligado (o padrão), a captura sai sem ele, mas a posição fica gravada: o editor mostra o
    /// ponteiro com Ctrl+M. Ligado, o editor abre com ele, e Ctrl+M esconde.
    /// </summary>
    public bool CapturePointer { get; set; }

    /// <summary>
    /// Ao fechar o editor de uma captura, guarda a imagem base e as anotações em dados\edicoes: reabrir o arquivo
    /// (pelas capturas recentes, Ctrl+Shift+9 ou o Explorer) traz as anotações editáveis de volta. Desligado, as
    /// guardadas são apagadas.
    /// </summary>
    public bool KeepEdits { get; set; } = true;

    /// <summary>
    /// A busca das capturas recentes procura também no texto das imagens: o OCR do Windows lê cada captura em segundo
    /// plano e guarda o texto em dados\texto-capturas.json. Desligado de fábrica (o que está na tela de alguém pode ser
    /// de um paciente, de um cliente); desligar apaga o arquivo.
    /// </summary>
    public bool SearchCaptureText { get; set; }

    /// <summary>Segundos que a miniatura fica na tela (0 = não mostrar).</summary>
    public int ThumbnailSeconds { get; set; } = 6;

    /// <summary>A miniatura fica até ser usada (arrastada, aberta ou fechada), sem sumir sozinha.</summary>
    public bool KeepThumbnail { get; set; }

    /// <summary>Abre o editor direto depois de cada captura, em vez da miniatura.</summary>
    public bool OpenEditorAfterCapture { get; set; }

    /// <summary>
    /// Fechar o editor de uma captura com alterações: "copySave" (o padrão desde a 2.9.0) copia a imagem editada e
    /// salva por cima do arquivo da captura, "copy" só copia (o arquivo fica com a captura original, sem o que foi
    /// escondido), "ask" pergunta. Imagens abertas do PC sempre perguntam.
    /// </summary>
    public string EditorClose { get; set; } = CloseCopyAndSave;

    /// <summary>
    /// A versão das opções de fábrica deste arquivo. 1 (2.9.0): o "copy" de fábrica do <see cref="EditorClose"/> virou
    /// "copySave"; um arquivo sem este campo é de antes e muda uma vez só, e quem voltar para "copy" fica com ele.
    /// </summary>
    public int Revision { get; set; } = 1;

    /// <summary>Este arquivo tinha o "copy" de antes da 2.9.0 e mudou agora: o App avisa uma vez (não vai para o JSON).</summary>
    internal bool CloseActionChanged { get; private set; }

    /// <summary>O OCR junta as linhas quebradas no meio da frase (parágrafos de PDF e slides saem corridos).</summary>
    public bool OcrJoinLines { get; set; } = true;

    /// <summary>Dicionário do OCR: "auto" (português, e inglês quando o texto é inglês), "pt" ou "en".</summary>
    public string OcrLanguage { get; set; } = "auto";

    /// <summary>A opção do OCR como o reconhecimento entende (método, não propriedade: não vai para o JSON).</summary>
    public Recognition.OcrLanguage OcrDictionary() => OcrLanguage switch
    {
        "pt" => Recognition.OcrLanguage.Portuguese,
        "en" => Recognition.OcrLanguage.English,
        _ => Recognition.OcrLanguage.Auto,
    };

    public const string CloseCopy = "copy";
    public const string CloseCopyAndSave = "copySave";
    public const string CloseAsk = "ask";
    public const string FormatPng = "png";
    public const string FormatJpeg = "jpg";

    /// <summary>Quadros por segundo da gravação em GIF (5 a 50; a janela oferece 10, 15, 20 e 30).</summary>
    public int RecordGifFps { get; set; } = 15;

    /// <summary>Quadros por segundo da gravação em vídeo (10 a 60; a janela oferece 15, 30 e 60).</summary>
    public int RecordVideoFps { get; set; } = 30;

    /// <summary>A gravação mostra o ponteiro do mouse.</summary>
    public bool RecordCursor { get; set; } = true;

    /// <summary>O vídeo (MP4) leva o som do computador: jogo, vídeo, chamada. O GIF não tem som.</summary>
    public bool RecordSound { get; set; } = true;

    /// <summary>O vídeo leva também o microfone. Desligado de fábrica: é a voz de quem está na sala.</summary>
    public bool RecordMicrophone { get; set; }

    /// <summary>
    /// Cor do desenho na tela (o modo do atalho drawToggle): 0 a 5, as cores do editor (vermelho, amarelo, verde,
    /// azul, preto, branco). As teclas 1 a 6 no modo trocam e gravam aqui.
    /// </summary>
    public int LiveDrawColor { get; set; }

    /// <summary>Espessura do desenho na tela: um índice de <see cref="Ink.ScreenInk.Widths"/> (2 = 5 DIPs, o padrão); a roda no modo troca e grava aqui.</summary>
    public int LiveDrawSize { get; set; } = Ink.ScreenInk.DefaultSize;

    /// <summary>Segundos até um risco do desenho na tela sumir sozinho, como a caneta laser; 0 (o padrão) = fica até apagar.</summary>
    public int LiveDrawFade { get; set; }

    /// <summary>Espera das capturas com atraso.</summary>
    public int DelaySeconds { get; set; } = 3;

    /// <summary>
    /// Só vale para a versão instalada em %LOCALAPPDATA%\Programs\Visor. Ao abrir, o app lê o valor do atalho na
    /// pasta Inicializar (<see cref="Infrastructure.Autostart.IsOn"/>), e não o contrário: nunca recria sozinho um atalho apagado.
    /// </summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>
    /// Ação → atalhos. Ações: area, fullscreen, repeatArea, areaDelayed, fullscreenDelayed,
    /// ocr, colorPicker, measure, pinArea, scrollCapture, activeWindow, recordGif e recordVideo (gravar a tela; o atalho
    /// de novo para), paste (abrir a imagem copiada),
    /// editLast (editar a última captura), drawToggle (liga e desliga o modo de desenho na tela) e drawClear (apagar o
    /// desenho; no modo, o Esc também apaga). Ex.: "Ctrl+Shift+1", "PrintScreen", "Alt+F9". Lista vazia = sem atalho.
    /// </summary>
    public Dictionary<string, string[]> Hotkeys { get; set; } = DefaultHotkeys();

    /// <summary>
    /// Ferramenta do editor → teclas (até duas; uma letra ou um número, sem Ctrl). Ferramentas: select, arrow, line,
    /// rectangle, ellipse, pen, text, highlight, pixelate, erase, counter, spotlight, crop, magnifier. Lista vazia = sem tecla.
    /// </summary>
    public Dictionary<string, string[]> ToolKeys { get; set; } = Editor.EditorShortcuts.Defaults();

    /// <summary>
    /// Na seleção de área, reconhecer as caixas em volta do mouse (um botão, um campo, um cartão, um painel): o clique
    /// pega a menor, e a roda passa para as maiores, a janela e o monitor. Desligado, o clique pega a janela, como antes.
    /// </summary>
    public bool SmartSelection { get; set; } = true;

    /// <summary>
    /// Espaço sobre um arquivo no Explorer (ou na área de trabalho) abre a pré-visualização, como o Quick Look do macOS.
    /// Nas capturas recentes e no converter/PDF, o Espaço vale sempre. Desligado de fábrica desde a 1.9.4: ligado, o app
    /// acompanha o foco de todas as janelas (SetWinEventHook fora do processo) e lê a seleção do Explorer, o perfil que a
    /// heurística dos antivírus associa a programas espiões.
    /// </summary>
    public bool ExplorerPreview { get; set; }

    /// <summary>Suavização do traço da caneta do editor: 0 desligada, 1 leve, 2 média (o padrão), 3 forte.</summary>
    public int PenSmoothing { get; set; } = 2;

    /// <summary>
    /// Procurar versão nova: a cópia instalada pergunta ao GitHub uma vez por dia. Desligado, o app não usa a internet,
    /// a não ser no "Procurar agora" das configurações.
    /// </summary>
    public bool NotifyUpdates { get; set; } = true;

    /// <summary>
    /// Baixar a versão nova e instalar sozinho quando ninguém está usando o PC; desligado, só avisa. Só vale com
    /// <see cref="NotifyUpdates"/>.
    /// </summary>
    public bool AutoUpdate { get; set; } = true;

    /// <param name="created">Não havia arquivo: primeira vez que o app abre.</param>
    /// <param name="problem">O arquivo não deu para ler e valem as opções de fábrica: o que dizer à pessoa; null se deu.</param>
    public static AppSettings Load(out bool created, out string? problem)
    {
        created = false;
        problem = null;
        var path = AppPaths.SettingsFile;
        if (!File.Exists(path))
        {
            var fresh = new AppSettings();
            fresh.Save();
            created = true;
            return fresh;
        }

        try
        {
            var settings = Parse(File.ReadAllText(path), out var rewrite);
            // Regrava para as opções novas (ou consertadas) aparecerem no arquivo.
            if (rewrite)
                settings.Save();
            return settings;
        }
        catch (Exception ex)
        {
            // Não sobrescreve o arquivo com defeito agora, mas a próxima mudança nas configurações sim: guarda uma cópia.
            Log.Error("settings.json inválido, usando os padrões", ex);
            problem = KeepCopy(path) is { } copy
                ? $"O settings.json está com defeito, e valem as opções de fábrica. O arquivo ficou guardado em {copy}."
                : "Não deu para ler o settings.json, e valem as opções de fábrica até reabrir o app.";
            return new AppSettings();
        }
    }

    /// <summary>Uma cópia do arquivo com defeito ao lado dele (settings.json.bak); null se nem copiar deu.</summary>
    internal static string? KeepCopy(string path)
    {
        var copy = path + ".bak";
        try
        {
            File.Copy(path, copy, overwrite: true);
            return copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Não deu para copiar {path}", ex);
            return null;
        }
    }

    /// <summary>
    /// Lê o JSON e conserta o que vier vazio ou fora da faixa: um "hotkeys": null editado à mão
    /// impedia o app de abrir. Ações que surgiram depois que o arquivo foi criado entram com o atalho padrão.
    /// </summary>
    /// <param name="rewrite">Faltava ou foi consertada alguma opção: vale regravar o arquivo.</param>
    internal static AppSettings Parse(string json, out bool rewrite)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, Json) ?? new AppSettings();
        rewrite = HasMissingOptions(json);
        var hotkeys = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (action, keys) in settings.Hotkeys ?? [])
        {
            hotkeys[action] = keys?.Where(k => !string.IsNullOrWhiteSpace(k)).ToArray() ?? [];
            rewrite |= keys is null || hotkeys[action].Length != keys.Length;
        }
        foreach (var (action, keys) in DefaultHotkeys())
            rewrite |= hotkeys.TryAdd(action, keys);
        settings.Hotkeys = hotkeys;
        rewrite |= FromAltDrawing(json, settings);
        var tools = new Dictionary<string, string[]>(settings.ToolKeys ?? new(), StringComparer.OrdinalIgnoreCase);
        rewrite |= Editor.EditorShortcuts.Repair(tools);
        settings.ToolKeys = tools;
        if (string.IsNullOrWhiteSpace(settings.SaveFolder))
        {
            settings.SaveFolder = AppPaths.DefaultSaveFolder;
            rewrite = true;
        }
        settings.ThumbnailSeconds = Math.Clamp(settings.ThumbnailSeconds, 0, 60);
        settings.DelaySeconds = Math.Clamp(settings.DelaySeconds, 1, 30);
        settings.JpegQuality = Math.Clamp(settings.JpegQuality, 10, 100);
        settings.PenSmoothing = Math.Clamp(settings.PenSmoothing, 0, 3);
        settings.RecordGifFps = Math.Clamp(settings.RecordGifFps, 5, 50);
        settings.RecordVideoFps = Math.Clamp(settings.RecordVideoFps, 10, 60);
        settings.LiveDrawColor = Math.Clamp(settings.LiveDrawColor, 0, Editor.EditorPalette.Swatches.Length - 1);
        settings.LiveDrawSize = Math.Clamp(settings.LiveDrawSize, 0, Ink.ScreenInk.Widths.Length - 1);
        settings.LiveDrawFade = Math.Clamp(settings.LiveDrawFade, 0, 60);
        if (settings.EditorClose is not (CloseCopy or CloseCopyAndSave or CloseAsk)
            || (settings.EditorClose == CloseCopy && !HasOption(json, "revision")))
        {
            settings.CloseActionChanged = settings.EditorClose == CloseCopy;
            settings.EditorClose = CloseCopyAndSave;
            rewrite = true;
        }
        settings.Revision = 1;
        if (settings.OcrLanguage is not ("auto" or "pt" or "en"))
        {
            settings.OcrLanguage = "auto";
            rewrite = true;
        }
        if (string.IsNullOrWhiteSpace(settings.FileName))
        {
            settings.FileName = Output.FileNameTemplate.Default;
            rewrite = true;
        }
        // Aceita "JPEG", "jpeg" e "PNG" escritos à mão; o resto vira PNG.
        var format = settings.CaptureFormat?.Trim().ToLowerInvariant() is "jpg" or "jpeg" ? FormatJpeg : FormatPng;
        if (format != settings.CaptureFormat)
        {
            settings.CaptureFormat = format;
            rewrite = true;
        }
        return settings;
    }

    /// <summary>
    /// O arquivo da 2.2.0 (desenho segurando Alt, com a chave "liveDraw"): o Ctrl+Shift+0 de fábrica do apagar passa
    /// a ligar o modo, e as três espessuras de antes (3, 5 e 8) viram as mesmas da lista nova.
    /// </summary>
    private static bool FromAltDrawing(string json, AppSettings settings)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("liveDraw", out _))
            return false;
        var hotkeys = settings.Hotkeys;
        if (hotkeys.TryGetValue("drawToggle", out var toggle) && toggle.Length == 0
            && hotkeys.TryGetValue("drawClear", out var clear) && clear is ["Ctrl+Shift+0"])
        {
            hotkeys["drawToggle"] = clear;
            hotkeys["drawClear"] = [];
        }
        settings.LiveDrawSize = Math.Clamp(settings.LiveDrawSize, 0, 2) + 1;
        return true;
    }

    private static HashSet<string> Options(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return document.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool HasOption(string json, string name) => Options(json).Contains(name);

    /// <summary>O arquivo não tem alguma das opções atuais (foi criado por uma versão anterior).</summary>
    private static bool HasMissingOptions(string json)
    {
        var present = Options(json);
        return typeof(AppSettings).GetProperties().Any(p => !present.Contains(JsonNamingPolicy.CamelCase.ConvertName(p.Name)));
    }

    /// <summary>O conteúdo que o <see cref="Save"/> grava.</summary>
    internal string ToJson() => JsonSerializer.Serialize(this, Json);

    public void Save()
    {
        try
        {
            SafeFile.WriteAllText(AppPaths.SettingsFile, ToJson());
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar settings.json", ex);
        }
    }

    private static Dictionary<string, string[]> DefaultHotkeys() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["area"] = ["PrintScreen", "Ctrl+Shift+2"],
        ["fullscreen"] = ["Ctrl+Shift+1"],
        ["repeatArea"] = ["Ctrl+Shift+3"],
        ["areaDelayed"] = [],
        ["fullscreenDelayed"] = [],
        ["ocr"] = ["Ctrl+Shift+4"],
        ["colorPicker"] = ["Ctrl+Shift+5"],
        ["measure"] = ["Ctrl+Shift+6"],
        ["pinArea"] = [],
        ["scrollCapture"] = ["Ctrl+Shift+7"],
        ["activeWindow"] = [],
        // Os do ShareX: Shift+PrtSc grava vídeo e Ctrl+Shift+PrtSc grava GIF.
        ["recordGif"] = ["Ctrl+Shift+PrintScreen"],
        ["recordVideo"] = ["Shift+PrintScreen"],
        // Ctrl+Shift+V seria o natural, mas em muitos programas é "colar sem formatação".
        ["paste"] = ["Ctrl+Shift+8"],
        ["editLast"] = ["Ctrl+Shift+9"],
        // Continua o Ctrl+Shift+1 a 9 do app. No modo, o Esc apaga tudo.
        ["drawToggle"] = ["Ctrl+Shift+0"],
        ["drawClear"] = [],
    };
}
