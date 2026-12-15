using AegiNext.Application.Presets;

namespace AegiNext.Desktop.EffectLibrary;

internal sealed record LibraryListOrder(Guid Revision, EffectLibraryItemKind Kind, Guid[] Ids, Guid[] Selection)
{
    internal static IReadOnlyList<Guid> Insert(IReadOnlyList<Guid> ids, IReadOnlyList<Guid> selection, int boundary)
    {
        var selected = selection.ToHashSet();
        if (boundary < 0 || boundary > ids.Count || selected.Count == 0 || !selected.IsSubsetOf(ids))
        {
            return ids;
        }
        var result = ids.Where(id => !selected.Contains(id)).ToList();
        var insertion = ids.Take(boundary).Count(id => !selected.Contains(id));
        result.InsertRange(insertion, ids.Where(selected.Contains));
        return result;
    }

    internal int AdjacentBoundary(int direction)
    {
        var selected = Selection.ToHashSet();
        return direction < 0
            ? Array.FindIndex(Ids, selected.Contains) - 1
            : Array.FindLastIndex(Ids, selected.Contains) + 2;
    }
}
