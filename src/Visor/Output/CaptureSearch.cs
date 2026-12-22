using System.Globalization;
using System.Text;

namespace Visor.Output;

/// <summary>
/// A busca das capturas recentes: todas as palavras precisam aparecer no nome, na data ("21/12/2026", "dezembro") ou no
/// texto da captura, em qualquer ordem, sem diferença de acento nem de maiúscula.
/// </summary>
internal static class CaptureSearch
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>As palavras procuradas; vazio = não há busca.</summary>
    public static string[] Terms(string query) => Plain(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <param name="text">O texto lido na captura, ou null se a busca pelo texto está desligada (ou ainda não leu).</param>
    public static bool Matches(string[] terms, string name, DateTime when, string? text)
    {
        var about = Plain($"{name} {when.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} {when.ToString("dddd, d 'de' MMMM 'de' yyyy", Portuguese)}");
        var inside = text is null ? "" : Plain(text);
        return terms.All(t => about.Contains(t, StringComparison.Ordinal) || inside.Contains(t, StringComparison.Ordinal));
    }

    /// <summary>O pedaço do texto em volta da primeira palavra achada nele, numa linha só; null se nenhuma está no texto.</summary>
    public static string? Excerpt(string[] terms, string? text)
    {
        if (text is null)
            return null;
        // Forma composta: cada letra com acento é um caractere só, e as posições sem acento continuam as mesmas.
        var line = string.Join(' ', text.Normalize(NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var plain = Plain(line);
        if (plain.Length != line.Length)
            return null;
        var found = terms.Select(t => plain.IndexOf(t, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
        if (found < 0)
            return null;
        int start = Math.Max(0, found - 40), end = Math.Min(line.Length, found + 80);
        return (start > 0 ? "…" : "") + line[start..end].Trim() + (end < line.Length ? "…" : "");
    }

    /// <summary>Minúsculas e sem acento.</summary>
    internal static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
                plain.Append(char.ToLowerInvariant(letter));
        }
        return plain.ToString().Normalize(NormalizationForm.FormC);
    }
}
