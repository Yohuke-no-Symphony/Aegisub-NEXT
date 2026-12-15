using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Core.Projects;

/// <summary>Binding the clips and track indices that are snapshots of immutable projects; ownership is only maintained by the clips, with rendering occurring from the lower track to the upper track.</summary>
public sealed class ProjectClipIndex
{
    private readonly FrozenDictionary<Guid, ProjectLayer> clipsById;
    private readonly FrozenDictionary<Guid, ProjectLayer> clipsBySubtitleId;
    private readonly FrozenDictionary<Guid, ImmutableArray<ProjectLayer>> clipsByTrackId;
    private readonly FrozenDictionary<Guid, ImmutableArray<SubtitleLine>> subtitlesByTrackId;

    /// <summary>To create a reusable index for the verified project snapshot, no variable editor is required.</summary>
    public ProjectClipIndex(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        clipsById = document.Layers.ToFrozenDictionary(clip => clip.Id);
        clipsBySubtitleId = document.Layers.Where(clip => clip.SubtitleId.HasValue)
            .ToFrozenDictionary(clip => clip.SubtitleId!.Value);
        clipsByTrackId = document.Layers.GroupBy(clip => clip.TrackId)
            .ToFrozenDictionary(group => group.Key, group => group.OrderBy(clip => clip.Start).ToImmutableArray());
        subtitlesByTrackId = document.Subtitles.GroupBy(line => GetSubtitleTrackId(line.Id))
            .ToFrozenDictionary(group => group.Key, group => group.OrderBy(line => line.Start).ToImmutableArray());
        LayersInDrawingOrder = document.Tracks.Reverse().SelectMany(track => GetTrackClips(track.Id)).ToImmutableArray();
    }

    public ProjectDocument Document { get; }
    public ImmutableArray<ProjectLayer> LayersInDrawingOrder { get; }

    /// <summary>Obtain the clip with the specified stable identifier.</summary>
    public ProjectLayer GetClip(Guid clipId)
    {
        return clipsById[clipId];
    }

    /// <summary>Query clips based on the stability indicator. Returns false if no clips are found.</summary>
    public bool TryGetClip(Guid clipId, [NotNullWhen(true)] out ProjectLayer? clip)
    {
        return clipsById.TryGetValue(clipId, out clip);
    }

    /// <summary>Failed to obtain the unique clip corresponding to the subtitle. If it does not exist, a reference error will be thrown.</summary>
    public ProjectLayer GetSubtitleClip(Guid subtitleId)
    {
        return clipsBySubtitleId[subtitleId];
    }

    /// <summary>Obtain the track to which the subtitle clip belongs.</summary>
    public Guid GetSubtitleTrackId(Guid subtitleId)
    {
        return GetSubtitleClip(subtitleId).TrackId;
    }

    /// <summary>Obtain all the types of clips arranged along the track from the starting point.</summary>
    public ImmutableArray<ProjectLayer> GetTrackClips(Guid trackId)
    {
        return clipsByTrackId.GetValueOrDefault(trackId, []);
    }

    /// <summary>Obtain the subtitle load on the track; images and shapes do not participate in the subtitle style and text workflow.</summary>
    public ImmutableArray<SubtitleLine> GetTrackSubtitles(Guid trackId)
    {
        return subtitlesByTrackId.GetValueOrDefault(trackId, []);
    }
}
