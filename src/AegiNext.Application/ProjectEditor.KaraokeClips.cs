using AegiNext.Core.Timing;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>To modify the start and end times of a timing group through a single transaction, it is possible to achieve bidirectional synchronization according to the order specified in the text.</summary>
    public void SetKaraokeClipRange(Guid subtitleId, Guid clipId, MediaTime start, MediaTime end, bool linked = false)
    {
        Apply("Edit karaoke range", document => ProjectEditingOperations.SetKaraokeClipRange(document, subtitleId, clipId, start, end, linked));
    }

    /// <summary>Create a timing group using a text that explicitly specifies the number of undo operations required.</summary>
    public void CreateKaraokeClip(Guid subtitleId, int utf16Start, int utf16Length, MediaTime start, MediaTime end)
    {
        Apply("Create karaoke timing", document => ProjectEditingOperations.CreateKaraokeClip(document,
            subtitleId, utf16Start, utf16Length, start, end));
    }
    /// <summary>Use a single undo operation to split the Karaoke clip at the grapheme boundary.</summary>
    public void SplitKaraokeClip(Guid subtitleId, Guid clipId, int utf16Offset, MediaTime? splitTime = null)
    {
        Apply("Split karaoke clip", document => ProjectEditingOperations.SplitKaraokeClip(document, subtitleId, clipId, utf16Offset, splitTime));
    }

    /// <summary>Divide the clip equally by grapheme with a single undo operation.</summary>
    public void SplitKaraokeClipIntoGraphemes(Guid subtitleId, Guid clipId)
    {
        Apply("Split karaoke clip into graphemes", document => ProjectEditingOperations.SplitKaraokeClipIntoGraphemes(document, subtitleId, clipId));
    }

    /// <summary>Merge closely adjacent and compatible karaoke clips into a single transaction.</summary>
    public void MergeKaraokeClips(Guid subtitleId, Guid firstId, Guid secondId)
    {
        Apply("Merge karaoke clips", document => ProjectEditingOperations.MergeKaraokeClips(document, subtitleId, firstId, secondId));
    }
}
