using System.Windows;
using Captura.Editor;

namespace Captura.Annotating;

/// <summary>
/// Contas numa lista de anotações por posição (trocar, tirar, levar para cima ou para baixo), iguais no editor e no
/// quadro (1.9.2). As listas são imutáveis: cada conta devolve uma nova, que o documento grava num passo do desfazer.
/// </summary>
internal static class AnnotationList
{
    /// <summary>A lista com os itens das posições <paramref name="indices"/> trocados por <paramref name="replace"/>.</summary>
    public static IReadOnlyList<Annotation> Replace(IReadOnlyList<Annotation> items, IReadOnlyCollection<int> indices, Func<Annotation, Annotation> replace)
    {
        var copy = items.ToArray();
        foreach (var i in indices)
            copy[i] = replace(copy[i]);
        return copy;
    }

    /// <summary>A lista sem as posições <paramref name="indices"/>.</summary>
    public static IReadOnlyList<Annotation> Remove(IReadOnlyList<Annotation> items, IReadOnlyCollection<int> indices) =>
        [.. items.Where((_, i) => !indices.Contains(i))];

    /// <summary>
    /// Os itens escolhidos levados para cima de tudo (<paramref name="front"/>) ou para baixo de tudo, na mesma ordem
    /// entre eles; devolve também as posições novas deles.
    /// </summary>
    public static (IReadOnlyList<Annotation> Items, int[] Indices) Reorder(IReadOnlyList<Annotation> items, IReadOnlyCollection<int> indices, bool front)
    {
        var chosen = indices.Order().Select(i => items[i]).ToArray();
        var rest = items.Where((_, i) => !indices.Contains(i)).ToArray();
        Annotation[] result = front ? [.. rest, .. chosen] : [.. chosen, .. rest];
        var start = front ? rest.Length : 0;
        return (result, [.. Enumerable.Range(start, chosen.Length)]);
    }

    /// <summary>A caixa em volta de tudo (vazia num quadro vazio).</summary>
    public static Rect BoundsOf(IEnumerable<Annotation> items)
    {
        var bounds = Rect.Empty;
        foreach (var item in items)
            bounds.Union(item.Bounds);
        return bounds;
    }
}
