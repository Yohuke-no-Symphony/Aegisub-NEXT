using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Enable or disable highlights within a revocable transaction. Keep the disabled clips available for later restoration.</summary>
    public void SetSubtitleKaraokeEnabled(Guid subtitleId, bool enabled)
    {
        Apply(enabled ? "Enable subtitle highlight" : "Disable subtitle highlight", document =>
            ProjectEditingOperations.SetSubtitleKaraokeEnabled(document, subtitleId, enabled));
    }

    /// <summary>Within a revocable transaction, it's possible to replace the text range and synchronize the local styles with the karaoke settings.</summary>
    public void ReplaceSubtitleTextRange(Guid subtitleId, int utf16Start, int utf16Length, string replacement)
    {
        // Loaded snapshots are structurally valid, but their effects may not have been compiled yet.
        Apply("Edit subtitle text", document => ProjectEditingOperations.BuildSubtitleTextReplacement(
            document, subtitleId, utf16Start, utf16Length, replacement), validateAllEffects: true);
    }

    /// <summary>Merge the electoral district style within a revocable transaction.</summary>
    public void ApplySubtitleInlineStyle(Guid subtitleId, int utf16Start, int utf16Length, SubtitleInlineStyleOverride style)
    {
        Apply("Apply subtitle inline style", document => ProjectEditingOperations.ApplySubtitleInlineStyle(
            document, subtitleId, utf16Start, utf16Length, style));
    }

    /// <summary>Clear the election area coverage within a revocable transaction.</summary>
    public void ClearSubtitleInlineStyle(Guid subtitleId, int utf16Start, int utf16Length)
    {
        Apply("Clear subtitle inline style", document => ProjectEditingOperations.ClearSubtitleInlineStyle(
            document, subtitleId, utf16Start, utf16Length));
    }

    /// <summary>Apply the full-line style, remove any overlapping areas, and retain the karaoke feature.</summary>
    public void ApplySubtitleStyle(Guid subtitleId, SubtitleStyle style)
    {
        Apply("Apply subtitle style", document => ProjectEditingOperations.ApplySubtitleStyle(document, subtitleId, style));
    }

    /// <summary>A clip can be used to modify the duration of a clip, and the subsequent timing can be postponed accordingly.</summary>
    public void SetKaraokeClipDuration(Guid subtitleId, Guid clipId, MediaTime duration)
    {
        Apply("Edit karaoke duration", document => ProjectEditingOperations.SetKaraokeClipDuration(document, subtitleId, clipId, duration));
    }
}
