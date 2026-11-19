using System.Text;
using System.Text.RegularExpressions;

namespace Captura.Output;

/// <summary>
/// Modelo do nome dos arquivos das capturas (como o "Filename Template" do Shottr 1.10), das configurações.
/// As palavras entre chaves viram partes da data e da hora ou o programa da frente na hora da captura;
/// o resto fica como está. Nome repetido ganha " (2)" ao salvar, então um modelo sem data também serve.
/// </summary>
internal static partial class FileNameTemplate
{
    public const string Default = "Captura {data} {hora}";

    private const int MaxLength = 150;

    // Os que o Windows não aceita no nome (a lista fixa: Path.GetInvalidFileNameChars depende do sistema).
    private const string Invalid = "\\/:*?\"<>|";

    /// <summary>As palavras do modelo e um exemplo de cada, na ordem em que a janela de configurações mostra.</summary>
    public static readonly (string Token, string Example)[] Tokens =
    [
        ("{data}", "2026-11-19"),
        ("{hora}", "14.30.05"),
        ("{ano}", "2026"),
        ("{mes}", "11"),
        ("{dia}", "19"),
        ("{programa}", "o da frente, como Google Chrome"),
    ];

    // Nomes que o Windows reserva para dispositivos, mesmo com extensão (CON.png não abre).
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Token();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>
    /// O nome (sem extensão) para uma captura feita em <paramref name="when"/>. Sem <paramref name="program"/>
    /// (fora do atalho, ou o Visor estava na frente), o {programa} some com o espaço que sobrar. Caracteres que o
    /// Windows não aceita viram "-"; um resultado vazio volta ao <see cref="Default"/>.
    /// </summary>
    public static string Format(string? template, DateTime when, string? program = null)
    {
        var name = Expand(string.IsNullOrWhiteSpace(template) ? Default : template, when, program);
        if (name.Length == 0)
            name = Expand(Default, when, program);
        return name;
    }

    private static string Expand(string template, DateTime when, string? program)
    {
        var text = Token().Replace(template, match => match.Groups[1].Value.Trim().ToLowerInvariant() switch
        {
            "data" => when.ToString("yyyy-MM-dd"),
            "hora" => when.ToString("HH.mm.ss"),
            "ano" => when.ToString("yyyy"),
            "mes" or "mês" => when.ToString("MM"),
            "dia" => when.ToString("dd"),
            "programa" => program ?? "",
            _ => match.Value, // palavra desconhecida fica como foi escrita (o Windows aceita as chaves)
        });
        var clean = new StringBuilder(text.Length);
        foreach (var c in text)
            clean.Append(char.IsControl(c) || Invalid.Contains(c) ? '-' : c);
        var name = Spaces().Replace(clean.ToString(), " ").Trim(' ', '.', '-', '_');
        if (name.Length > MaxLength)
            name = name[..MaxLength].TrimEnd(' ', '.');
        if (Reserved.Contains(name))
            name += "_";
        return name;
    }

    /// <summary>Como o modelo fica agora (para a prévia nas configurações), com um programa de exemplo.</summary>
    public static string Preview(string? template, DateTime when) => Format(template, when, "Google Chrome");
}
