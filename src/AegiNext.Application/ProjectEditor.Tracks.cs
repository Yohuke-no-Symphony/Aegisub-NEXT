using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Add a track with a stable identity, as a revocable transaction.</summary>
    public Guid AddTrack(string name)
    {
        var track = new ProjectTrack { Name = name };
        Apply("Add track", document => ProjectEditingOperations.AddTrack(document, track));
        return track.Id;
    }

    /// <summary>Rename the track while retaining the clip and effect identities.</summary>
    public void RenameTrack(Guid trackId, string name)
    {
        Apply("Rename track", document => ProjectEditingOperations.RenameTrack(document, trackId, name));
    }

    /// <summary>It allows you to set tracks to be hidden during previewing and video rendering, with the ability to undo this setting.</summary>
    public void SetTrackHidden(Guid trackId, bool hidden)
    {
        Apply(hidden ? "Hide track" : "Show track", document => ProjectEditingOperations.SetTrackHidden(document, trackId, hidden));
    }

    /// <summary>Set the track to use the default style for subsequent creation; only synchronize the existing subtitle when it is explicitly enabled.</summary>
    public void SetSubtitleTrackStyle(Guid trackId, Guid presetId, string presetName, SubtitleStyle style, bool updateExisting = false)
    {
        Apply("Apply subtitle track style", document =>
            ProjectEditingOperations.SetSubtitleTrackStyle(document, trackId, presetId, presetName, style, updateExisting));
    }

    /// <summary>Switch the automatic style of the new subtitle for the track, while retaining the track snapshot and the existing subtitle.</summary>
    public void SetSubtitleTrackAutoApplyStyle(Guid trackId, bool enabled)
    {
        Apply("Toggle subtitle track automatic style", document =>
            ProjectEditingOperations.SetSubtitleTrackAutoApplyStyle(document, trackId, enabled));
    }

    /// <summary>Delete a track and all its clips in a reversible transaction; this allows projects to temporarily have no tracks.</summary>
    public void RemoveTrack(Guid trackId)
    {
        Apply("Remove track", document => ProjectEditingOperations.RemoveTrack(document, trackId));
    }

    /// <summary>Adjust the track display and stacking order, so that the clip maintains its stable identity.</summary>
    public void MoveTrack(Guid trackId, int newIndex)
    {
        Apply("Reorder tracks", document => ProjectEditingOperations.MoveTrack(document, trackId, newIndex));
    }

    /// <summary>Move the subtitle to the target track, preserving the time, layer, and animation; reject any collisions for the entire process.</summary>
    public void MoveSubtitleToTrack(Guid subtitleId, Guid trackId)
    {
        Apply("Move subtitle to track", document => ProjectEditingOperations.MoveSubtitleToTrack(document, subtitleId, trackId));
    }

    /// <summary>The atomic adjustment of clips and intervals; maintaining the phase of content during overall movement, using existing animation semantics for trimming or stretching.</summary>
    public void MoveSubtitleClip(Guid subtitleId, Guid trackId, MediaTime start, MediaTime end, TimelineEditMode mode, bool move)
    {
        Apply("Edit subtitle clip", document => ProjectEditingOperations.MoveSubtitleClip(document, subtitleId, trackId, start, end, mode, move));
    }
    /// <summary>Adjust the track and time of any type of clip within a revocable transaction.</summary>
    public void MoveClip(Guid clipId, Guid trackId, MediaTime start, MediaTime end, TimelineEditMode mode, bool move)
    {
        Apply("Edit clip", document => ProjectEditingOperations.MoveClip(document, clipId, trackId, start, end, mode, move));
    }
}
