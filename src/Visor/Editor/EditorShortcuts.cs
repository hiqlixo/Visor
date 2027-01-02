using System.Windows.Input;

namespace Visor.Editor;

/// <summary>
/// As teclas das ferramentas do editor, que dá para trocar nas configurações (settings.json → "toolKeys"). Cada
/// ferramenta tem até duas teclas, uma letra (A–Z) ou um número (0–9, também o do teclado numérico), sem Ctrl nem
/// Alt. Uma tecla de ferramenta ganha das fixas do editor (cores de 1 a 6, F da moldura, I das informações): um
/// número que nenhuma ferramenta usa continua escolhendo a cor.
/// </summary>
internal static class EditorShortcuts
{
    /// <summary>Nome no settings.json, nome na tela e a ferramenta. Linha é a seta sem ponta (a mesma ferramenta).</summary>
    public static readonly (string Id, string Label, EditorTool Tool)[] Tools =
    [
        ("select", "Selecionar e mover", EditorTool.Select),
        ("arrow", "Seta", EditorTool.Arrow),
        ("line", "Linha", EditorTool.Arrow),
        ("rectangle", "Retângulo", EditorTool.Rectangle),
        ("ellipse", "Elipse", EditorTool.Ellipse),
        ("pen", "Caneta", EditorTool.Pen),
        ("text", "Texto", EditorTool.Text),
        ("highlight", "Marca-texto", EditorTool.Highlight),
        ("pixelate", "Esconder dados", EditorTool.Pixelate),
        ("erase", "Borracha inteligente", EditorTool.Erase),
        ("counter", "Contador numerado", EditorTool.Counter),
        ("spotlight", "Holofote", EditorTool.Spotlight),
        ("crop", "Recortar", EditorTool.Crop),
        ("magnifier", "Lupa", EditorTool.Magnifier), // depois das outras: nas teclas já gravadas, quem tinha o M continua com ele
        ("pointer", "Ponteiro do mouse", EditorTool.Pointer), // depois, pelo mesmo motivo (o U)
        ("ruler", "Régua", EditorTool.Ruler), // por último, idem (o G de réGua; o R é do retângulo)
    ];

    /// <summary>
    /// As de fábrica: as letras do Shottr, e o 1 na seleção (o "mouse"), para voltar a ela sem tirar a mão do
    /// lado esquerdo do teclado. Por isso a 1ª cor (vermelho) não tem número: clique nela, ou tire o 1 da seleção.
    /// </summary>
    public static Dictionary<string, string[]> Defaults() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["select"] = ["1", "V"],
        ["arrow"] = ["A"],
        ["line"] = ["L"],
        ["rectangle"] = ["R"],
        ["ellipse"] = ["E", "O"],
        ["pen"] = ["D"],
        ["text"] = ["T"],
        ["highlight"] = ["H"],
        ["pixelate"] = ["P"],
        ["erase"] = ["B"],
        ["counter"] = ["N"],
        ["spotlight"] = ["S"],
        ["crop"] = ["C"],
        ["magnifier"] = ["M"],
        ["pointer"] = ["U"],
        ["ruler"] = ["G"],
    };

    /// <summary>A tecla como vai para o settings.json ("A", "7"); null se não serve para ferramenta.</summary>
    public static string? Name(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
        _ => null,
    };

    /// <summary>"a", " V ", "7" → o nome certo; o resto (vazio, "Ctrl+A", "F1") → null.</summary>
    public static string? Normalize(string? text)
    {
        var t = text?.Trim().ToUpperInvariant();
        return t is { Length: 1 } && (t[0] is >= 'A' and <= 'Z' or >= '0' and <= '9') ? t : null;
    }

    /// <summary>
    /// Conserta o que veio do settings.json: teclas inválidas e repetidas saem (a mesma tecla em duas ferramentas
    /// fica com a primeira da lista), até duas por ferramenta, e ferramentas que faltam entram com as de fábrica.
    /// </summary>
    /// <returns>Se mudou algo (vale regravar o arquivo).</returns>
    public static bool Repair(Dictionary<string, string[]> keys)
    {
        var changed = false;
        var used = new HashSet<string>();
        var defaults = Defaults();
        var known = Tools.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var id in keys.Keys.Where(k => !known.Contains(k)).ToList())
        {
            keys.Remove(id);
            changed = true;
        }
        foreach (var (id, _, _) in Tools)
        {
            if (!keys.TryGetValue(id, out var list) || list is null)
            {
                // Uma ferramenta nova (ou apagada à mão): as de fábrica que ninguém pegou.
                list = defaults[id];
                changed = true;
            }
            var clean = list.Select(Normalize).OfType<string>().Where(used.Add).Take(2).ToArray();
            changed |= !clean.SequenceEqual(list);
            keys[id] = clean;
        }
        return changed;
    }

    /// <summary>Tecla → ferramenta, para o editor; a primeira ferramenta da lista ganha se repetir.</summary>
    public static Dictionary<string, string> Map(Dictionary<string, string[]> keys)
    {
        var map = new Dictionary<string, string>();
        foreach (var (id, _, _) in Tools)
            foreach (var key in keys.GetValueOrDefault(id) ?? [])
                if (Normalize(key) is { } name)
                    map.TryAdd(name, id);
        return map;
    }

    /// <summary>"1 ou V", "R", "nenhuma": o texto das dicas dos botões.</summary>
    public static string Describe(Dictionary<string, string[]> keys, string id) =>
        keys.GetValueOrDefault(id) is { Length: > 0 } list ? string.Join(" ou ", list) : "sem tecla";
}
