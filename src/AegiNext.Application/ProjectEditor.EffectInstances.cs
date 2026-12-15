using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>In a reversible transaction, add full-time source code snapshots of effects for the clip.</summary>
    public void AddEffectInstances(Guid layerId, string name, string source,
        ImmutableDictionary<string, EffectScriptParameterValue>? parameters = null, AnimationTrackTarget? targetContext = null)
    {
        AddEffectInstances([layerId], name, source, parameters, targetContext);
    }

    /// <summary>To add ordered instances to the selected clips in batches, any failure by any member will not modify the snapshot and history.</summary>
    public void AddEffectInstances(IReadOnlyCollection<Guid> layerIds, string name, string source,
        ImmutableDictionary<string, EffectScriptParameterValue>? parameters = null, AnimationTrackTarget? targetContext = null)
    {
        Apply("Add effect instances", document => ProjectEditingOperations.AddEffectInstances(document, layerIds,
            name, source, parameters, targetContext));
    }

    /// <summary>Commit all fixed parameters of the instance at once; illegal parameters are retained in the original instance and historical records.</summary>
    public void UpdateEffectInstance(Guid layerId, Guid instanceId, ImmutableDictionary<string, EffectScriptParameterValue> parameters)
    {
        Apply("Update effect parameters", document => ProjectEditingOperations.UpdateEffectInstance(document, layerId, instanceId, parameters));
    }

    /// <summary>Atoms update a set of specific instances, maintaining their stable identities.</summary>
    public void UpdateEffectInstances(IReadOnlyCollection<EffectInstanceId> instances, Func<EffectInstance, EffectInstance> update)
    {
        Apply("Update effect instances", document => ProjectEditingOperations.UpdateEffectInstances(document, instances, update));
    }

    /// <summary>Set the instance content period and re-validate the duration adaptation, corresponding to one cancellation.</summary>
    public void SetEffectInstanceTiming(Guid layerId, Guid instanceId, MediaTime start, MediaTime end)
    {
        Apply("Set effect instance timing", document => ProjectEditingOperations.SetEffectInstanceTiming(document, layerId, instanceId, start, end));
    }

    /// <summary>Enable or disable an instance without modifying the underlying animation.</summary>
    public void SetEffectInstanceEnabled(Guid layerId, Guid instanceId, bool isEnabled)
    {
        SetEffectInstanceEnabled([new(layerId, instanceId)], isEnabled);
    }

    /// <summary>You can enable or disable multiple instances at the same time, while maintaining the order of the stack.</summary>
    public void SetEffectInstanceEnabled(IReadOnlyCollection<EffectInstanceId> instances, bool isEnabled)
    {
        Apply("Set effect instance enabled", document => ProjectEditingOperations.SetEffectInstanceEnabled(document, instances, isEnabled));
    }

    /// <summary>Move the instance to a specified zero-based stack position within the same parent clip.</summary>
    public void MoveEffectInstance(Guid layerId, Guid instanceId, int newIndex)
    {
        Apply("Reorder effect instance", document => ProjectEditingOperations.MoveEffectInstance(document, layerId, instanceId, newIndex));
    }

    /// <summary>Only the selected effect instances are deleted, while the parent clip remains intact.</summary>
    public void RemoveEffectInstance(Guid layerId, Guid instanceId)
    {
        RemoveEffectInstances([new(layerId, instanceId)]);
    }

    /// <summary>This command is used to delete all specified instances by canceling the transaction.</summary>
    public void RemoveEffectInstances(IReadOnlyCollection<EffectInstanceId> instances)
    {
        Apply("Remove effect instances", document => ProjectEditingOperations.RemoveEffectInstances(document, instances));
    }
}
