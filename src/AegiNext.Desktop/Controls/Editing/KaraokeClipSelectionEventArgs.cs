using System.Collections.Immutable;

namespace AegiNext.Desktop.Controls;

/// <summary>Request for stable clips on the karaoke stage.</summary>
public sealed class KaraokeClipSelectionEventArgs(IReadOnlyList<Guid> selectedClipIds, Guid? primaryClipId) : EventArgs
{
    /// <summary>The selected clips are arranged in chronological order, with stable IDs as snapshots.</summary>
    public IReadOnlyList<Guid> SelectedClipIds { get; } = selectedClipIds.ToImmutableArray();
    /// <summary>The current selection used for single clip attributes and dragging; returns null when the selection is empty.</summary>
    public Guid? PrimaryClipId { get; } = primaryClipId;
}
