using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>Freezes the complete identity of the effect lines within the same clip, subsequent insertion of anchor points, and project snapshots.</summary>
public sealed class TimelineEffectClipReorderEventArgs(TimelineEffectClipId id, TimelineEffectClipId? beforeId,
    ProjectDocument expectedDocument) : EventArgs
{
    public TimelineEffectClipId Id { get; } = id;
    public TimelineEffectClipId? BeforeId { get; } = beforeId;
    public ProjectDocument ExpectedDocument { get; } = expectedDocument;
}
