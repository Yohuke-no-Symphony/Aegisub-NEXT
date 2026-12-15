using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Create or update the text animation range and overwrite order within a revocable transaction.</summary>
    public void SetSubtitleAnimationRange(Guid subtitleId, SubtitleAnimationRange range, int? index = null)
    {
        Apply("Edit subtitle animation range", document => ProjectEditingOperations.SetSubtitleAnimationRange(document, subtitleId, range, index));
    }

    /// <summary>Delete the range in a revocable transaction and clean up all its animation tracks.</summary>
    public void RemoveSubtitleAnimationRange(Guid subtitleId, Guid rangeId)
    {
        Apply("Remove subtitle animation range", document => ProjectEditingOperations.RemoveSubtitleAnimationRange(document, subtitleId, rangeId));
    }

    /// <summary>In a revocable transaction, adjust the order of text animation coverage.</summary>
    public void MoveSubtitleAnimationRange(Guid subtitleId, Guid rangeId, int index)
    {
        Apply("Move subtitle animation range", document => ProjectEditingOperations.MoveSubtitleAnimationRange(document, subtitleId, rangeId, index));
    }
}
