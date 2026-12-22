using Visor.Settings;

namespace Visor.Tray;

/// <summary>
/// Uma função do menu da bandeja e da lateral das capturas recentes: o comando (o mesmo da linha de
/// comando), o nome, o ícone (Segoe Fluent Icons) e se é uma captura (o menu, ou a janela, precisa sair
/// da tela antes de a imagem congelar).
/// </summary>
internal sealed record MenuCommand(string Command, string Label, char Glyph, bool Capture = false);

/// <summary>As funções, nos grupos e na ordem do menu da bandeja.</summary>
internal static class MenuCommands
{
    public static MenuCommand[] Captures { get; } =
    [
        new("area", "Capturar área", '', Capture: true),
        new("fullscreen", "Capturar tela inteira", '', Capture: true),
        new("repeatArea", "Repetir última área", '', Capture: true),
        new("scrollCapture", "Captura com rolagem", '', Capture: true),
        new("recordGif", "Gravar GIF", '\uF4A9', Capture: true),
        new("recordVideo", "Gravar vídeo (MP4)", '\uE714', Capture: true),
    ];

    /// <summary>As capturas com atraso (o submenu "Com atraso" da bandeja); o nome ganha os segundos.</summary>
    public static MenuCommand[] Delayed { get; } =
    [
        new("areaDelayed", "Área", '', Capture: true),
        new("fullscreenDelayed", "Tela inteira", '', Capture: true),
    ];

    /// <summary>O cronômetro do "Com atraso".</summary>
    public const char DelayedGlyph = '';

    public static MenuCommand[] Tools { get; } =
    [
        new("ocr", "Copiar texto da tela (OCR)", '', Capture: true),
        new("ocrTable", "Copiar tabela da tela (OCR)", '\uF232', Capture: true),
        new("colorPicker", "Conta-gotas", '', Capture: true),
        new("measure", "Régua", '', Capture: true),
        new("pinArea", "Fixar área na tela", '', Capture: true),
        new("drawToggle", "Desenhar na tela", '\uEDC6'),
        new("drawClear", "Apagar o desenho da tela", '\uE75C'),
    ];

    public static MenuCommand[] Images { get; } =
    [
        new("open", "Abrir imagem…", ''),
        new("paste", "Abrir imagem copiada", ''),
        new("editLast", "Editar última captura", ''),
        new("board", "Quadro branco", '\uE70F'),
        new("batch", "Converter ou juntar em PDF…", ''),
    ];

    public static MenuCommand Recent { get; } = new("recent", "Capturas recentes", '');

    public static MenuCommand Folder { get; } = new("folder", "Pasta das capturas", '');

    public static MenuCommand Settings { get; } = new("settings", "Configurações…", '');

    /// <summary>Só aparece com uma versão nova em Releases; o nome ganha o número dela.</summary>
    public static MenuCommand Update { get; } = new("update", "Baixar a versão nova", '\uE896');

    public static MenuCommand Quit { get; } = new("quit", "Sair", '');

    /// <summary>O nome de uma captura com atraso com os segundos das configurações ("Área em 3 s").</summary>
    public static string DelayedLabel(MenuCommand command, int seconds) => $"{command.Label} em {seconds} s";

    /// <summary>"Baixar a versão 2.9.0".</summary>
    public static string UpdateLabel(string version) => $"Baixar a versão {version}";

    /// <summary>Os atalhos da ação como o menu mostra ("PrtSc, Ctrl+Shift+2"); null sem atalho.</summary>
    public static string? Shortcut(AppSettings settings, string action) =>
        settings.Hotkeys.TryGetValue(action, out var keys) && keys.Length > 0
            ? string.Join(", ", keys).Replace("PrintScreen", "PrtSc", StringComparison.OrdinalIgnoreCase)
            : null;
}
