using AegiNext.Core.Timing;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>In a reversible transaction, all selected clips are moved horizontally; conflicting or invalid members are not published as part of the modification.</summary>
    public void ShiftClips(IReadOnlyCollection<Guid> layerIds, MediaTime offset)
    {
        Apply("Move clips", document => ProjectEditingOperations.ShiftClips(document, layerIds, offset));
    }

    /// <summary>In a reversible transaction, the common boundary between two adjacent clips is moved simultaneously.</summary>
    public void RollClipBoundary(Guid leftId, Guid rightId, MediaTime boundary)
    {
        Apply("Edit clips", document => ProjectEditingOperations.RollClipBoundary(document, leftId, rightId, boundary));
    }

    /// <summary>By pasting the captured clips of the same project as independent copies, it is possible to align the source track with the target track. Each transaction returns the identity of the copy itself.</summary>
    public ClipPasteResult PasteClips(ClipClipboardContent content, MediaTime start, Guid? targetTrackId = null)
    {
        ClipPasteResult? result = null;
        Apply("Paste clips", document =>
        {
            result = ProjectEditingOperations.PasteClips(document, content, start, targetTrackId);
            return result.Document;
        });
        return result! with { Document = Snapshot };
    }

    /// <summary>In a reversible transaction, all the selected clips and corresponding subtitle lines are deleted, while project resources are retained.</summary>
    public void RemoveClips(IReadOnlyCollection<Guid> layerIds)
    {
        Apply("Delete clips", document => ProjectEditingOperations.RemoveClips(document, layerIds));
    }
}
