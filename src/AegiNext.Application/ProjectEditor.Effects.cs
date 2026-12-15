using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Once all the animation tracks of the selected non-group clips are cleared; no changes or new records are created. Entities with unknown identities will be rejected entirely.</summary>
    public void ClearAnimationTracks(IReadOnlyCollection<Guid> layerIds)
    {
        ArgumentNullException.ThrowIfNull(layerIds);
        var selection = layerIds.ToArray();
        Apply("Clear clip animation tracks", document => ProjectEditingOperations.ClearAnimationTracks(document, selection));
    }

    /// <summary>Clear all keyframes, ordered transforms, and node targets of the specified layer at once, while retaining other animations and static content.</summary>
    public void ClearAnimationTracks(IReadOnlyCollection<Guid> layerIds, AnimationProperty property)
    {
        ArgumentNullException.ThrowIfNull(layerIds);
        var selection = layerIds.ToArray();
        Apply("Clear animation property tracks", document => ProjectEditingOperations.ClearAnimationTracks(document, selection, property));
    }

    /// <summary>In a revocable transaction, complete animation targets can be cleared, while other ranges and states with the same properties remain intact.</summary>
    public void ClearAnimationTracks(IReadOnlyCollection<Guid> layerIds, AnimationTrackTarget target)
    {
        ArgumentNullException.ThrowIfNull(layerIds);
        var selection = layerIds.ToArray();
        Apply("Clear animation target tracks", document => ProjectEditingOperations.ClearAnimationTracks(document, selection, target));
    }

    /// <summary>Compile and compose scripts based on the target clips; retain existing animations, content identities, and paths that are not declared in the interval.</summary>
    public void ApplyEffectScript(Guid layerId, EffectScript script, AnimationTrackTarget? targetContext = null)
    {
        ApplyEffectScript([layerId], script, targetContext);
    }

    /// <summary>Compile all script tracks based on the duration and base value of each target clip, and commit them all at once. If any target fails, do not modify the snapshot or historical records.</summary>
    public void ApplyEffectScript(IReadOnlyCollection<Guid> layerIds, EffectScript script, AnimationTrackTarget? targetContext = null)
    {
        Apply("Apply effect script", document => ProjectEditingOperations.ApplyEffectScript(document, layerIds, script,
            targetContext: targetContext));
    }
}
