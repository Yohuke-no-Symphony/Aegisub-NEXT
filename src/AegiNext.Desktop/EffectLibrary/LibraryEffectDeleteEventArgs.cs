using System.Collections.Immutable;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>Request to delete fixed personal effect templates, or confirm the deletion of drafts that have not been saved yet.</summary>
public sealed class LibraryEffectDeleteEventArgs : EventArgs
{
    /// <summary>Fix a saved identity in a way that is compatible with single-item calls.</summary>
    public LibraryEffectDeleteEventArgs(Guid id) : this([id])
    {
    }

    /// <summary>Fix and deduplicate the saved identities; draft requests are marked with an independent identity.</summary>
    public LibraryEffectDeleteEventArgs(IEnumerable<Guid> ids, bool isDraftOnly = false, Guid? draftId = null)
    {
        ArgumentNullException.ThrowIfNull(ids);
        Ids = ids.Distinct().ToImmutableArray();
        IsDraftOnly = isDraftOnly;
        DraftId = draftId;
    }

    public ImmutableArray<Guid> Ids { get; }
    public bool IsDraftOnly { get; }
    public Guid? DraftId { get; }
    public Guid Id => DraftId ?? (Ids.IsEmpty ? Guid.Empty : Ids[0]);
}
