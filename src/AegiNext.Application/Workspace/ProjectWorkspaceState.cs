using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Workspace;

/// <summary>Personal editing and playback state for an open project.</summary>
public sealed record ProjectWorkspaceState
{
    public bool LoopPlayback { get; init; }
    public bool FollowPlayback { get; init; } = true;
    public MediaTime? Position { get; init; }
    public Guid? TrackId { get; init; }
    public Guid? CueId { get; init; }
    public Guid? LayerId { get; init; }
    public TimelineViewState Timeline { get; init; } = new();
    public WorkspaceTimelineViewport? Viewport { get; init; }
    public ImmutableArray<Guid> DisabledPreviewTrackIds { get; init; } = [];

    internal void Validate()
    {
        if (TrackId == Guid.Empty || CueId == Guid.Empty || LayerId == Guid.Empty ||
            DisabledPreviewTrackIds.IsDefault || DisabledPreviewTrackIds.Length > 100_000 ||
            DisabledPreviewTrackIds.Any(id => id == Guid.Empty) ||
            DisabledPreviewTrackIds.Distinct().Count() != DisabledPreviewTrackIds.Length ||
            Timeline is null || Viewport is { IsValid: false })
        {
            throw new InvalidDataException("Invalid project workspace state.");
        }

        Timeline.Validate();
    }
}
