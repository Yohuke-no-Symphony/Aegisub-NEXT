using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>An example of using the effect to preserve the animation layout and its associated effects in a transaction undo operation.</summary>
    public void MoveTimelineEffectRow(Guid layerId, TimelineEffectRowIdentity id, TimelineEffectRowIdentity? beforeId)
    {
        Apply("Reorder animation row", document => ProjectEditingOperations.MoveTimelineEffectRow(document, layerId, id, beforeId));
    }
}
