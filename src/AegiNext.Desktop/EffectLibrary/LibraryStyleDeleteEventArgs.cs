using System.Collections.Immutable;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>Request to delete fixed user-style identities, or confirm the discard of drafts that have not yet been saved.</summary>
public sealed class LibraryStyleDeleteEventArgs : EventArgs
{
    /// <summary>Fix a saved identity in a way that is compatible with single-item calls.</summary>
    public LibraryStyleDeleteEventArgs(Guid id) : this([id])
    {
    }

    /// <summary>Fix and deduplicate the saved identities; draft requests are marked with an independent identity.</summary>
    public LibraryStyleDeleteEventArgs(IEnumerable<Guid> ids, bool isDraftOnly = false, Guid? draftId = null)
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
