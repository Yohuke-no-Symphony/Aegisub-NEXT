using System.Collections.Immutable;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>Complete multiple clips at the same time, with a shared time shift.</summary>
public sealed class TimelineClipsMoveEventArgs(Guid primaryId, IEnumerable<Guid> layerIds, MediaTime offset) : EventArgs
{
    public Guid PrimaryId { get; } = primaryId;
    public ImmutableArray<Guid> LayerIds { get; } = [.. layerIds];
    public MediaTime Offset { get; } = offset;
}
