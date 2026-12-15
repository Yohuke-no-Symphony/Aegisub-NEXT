using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

/// <summary>The immutable clip snapshot of the same project clipboard ensures a fixed order of the source track and the track reference during copying, while retaining the project's identity for resources.</summary>
public sealed record ClipClipboardContent(
    Guid SourceProjectId,
    Guid PrimaryId,
    MediaTime EarliestStart,
    ImmutableArray<ProjectLayer> Layers,
    ImmutableArray<SubtitleLine> Subtitles,
    ImmutableArray<Guid> SourceTrackIds = default,
    Guid? ReferenceTrackId = null)
{
    public ImmutableArray<SubtitleColorTag> ColorTags { get; init; } = [];
    public ImmutableArray<ProjectSpeaker> Speakers { get; init; } = [];
}
