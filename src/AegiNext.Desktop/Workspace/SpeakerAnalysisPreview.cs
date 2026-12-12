using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Workspace;

internal sealed record SpeakerAnalysisPreview(Guid ResultId, MediaTime Start, MediaTime End,
    IReadOnlyList<ProjectSpeaker> Speakers, IReadOnlyList<SpeakerTurnPreview> Turns)
{
    internal string TimingMode { get; init; } = "activity_only";
    internal string? TimingFallbackReason { get; init; }
}
