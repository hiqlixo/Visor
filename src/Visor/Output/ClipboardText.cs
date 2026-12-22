using System.Runtime.InteropServices;
using System.Windows;
using Visor.Editor;
using Visor.Infrastructure;
using Visor.Recognition;

namespace Visor.Output;

/// <summary>
/// O texto dos atalhos globais (OCR, conta-gotas, régua) na área de transferência. Se outro programa está com ela,
/// mostra o texto e oferece tentar de novo; antes o resultado se perdia num "Falha na captura".
/// </summary>
internal static class ClipboardText
{
    /// <summary>Os testes trocam (para não mexer na área de transferência de quem usa o PC).</summary>
    internal static Action<string> Set { get; set; } = Clipboard.SetText;

    /// <summary>A tabela em dois formatos: texto com tabulação e HTML (quem cola escolhe). Os testes trocam.</summary>
    internal static Action<OcrTable> SetTable { get; set; } = table =>
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, table.ToText());
        data.SetData(DataFormats.Html, table.ToClipboardHtml());
        Clipboard.SetDataObject(data, copy: true); // continua lá depois de fechar o app
    };

    /// <summary>A pergunta quando a cópia falha: true = tentar de novo; os testes trocam.</summary>
    internal static Func<string, bool> AskRetry { get; set; } = text => DarkMessage.Ask(null,
        "Não deu para copiar", "Outro programa está usando a área de transferência. O que seria copiado:", Preview(text),
        MessageBoxResult.Cancel, ("Tentar de novo", MessageBoxResult.Yes), ("Desistir", MessageBoxResult.Cancel)) == MessageBoxResult.Yes;

    /// <summary>Copia o texto; false se a pessoa desistiu.</summary>
    public static bool Copy(string text) => Copy(text, () => Set(text));

    /// <summary>Copia a tabela, para colar em células no Excel; false se a pessoa desistiu.</summary>
    public static bool Copy(OcrTable table) => Copy(table.ToText(), () => SetTable(table));

    private static bool Copy(string text, Action set)
    {
        while (true)
        {
            try
            {
                set();
                return true;
            }
            catch (ExternalException ex)
            {
                Log.Error("Falha ao copiar o texto", ex); // o texto não vai para o log: pode ter dados de alguém
            }
            if (!AskRetry(text))
                return false;
        }
    }

    internal static string Preview(string text) => text.Length > 600 ? text[..599] + "…" : text;
}
