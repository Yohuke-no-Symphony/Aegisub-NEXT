using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Add a clip with independent source code for each target clip, covering the entire content period. If any target fails, the entire batch will be rejected.</summary>
    public static ProjectDocument AddEffectInstances(ProjectDocument document, IReadOnlyCollection<Guid> layerIds,
        string name, string source, ImmutableDictionary<string, EffectScriptParameterValue>? parameters = null,
        AnimationTrackTarget? targetContext = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layerIds);
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        ProjectValidator.Validate(document);
        var selection = layerIds.ToHashSet();
        if (targetContext?.TextRangeId.HasValue == true && selection.Count != 1)
        {
            throw new EffectScriptException("The effect instance for the subtitle clip must belong to a specific subtitle clip.");
        }
        if (selection.Count == 0)
        {
            return document;
        }
        var script = EffectScriptParser.Parse(source);
        var bound = EffectScriptParameterBinder.Bind(script, parameters);
        return AddBoundEffectInstances(document, selection, name, source, bound, targetContext, cancellationToken);
    }

    internal static ProjectDocument AddBoundEffectInstances(ProjectDocument document, HashSet<Guid> selection,
        string name, string source, ImmutableDictionary<string, EffectScriptParameterValue> bound,
        AnimationTrackTarget? targetContext, CancellationToken cancellationToken)
    {
        var layers = MapTrackLayers(document.Layers, layer =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!selection.Remove(layer.Id))
            {
                return layer;
            }
            var (start, end) = LayerAnimationTiming.GetRange(layer);
            var instance = new EffectInstance
            {
                Name = name, Source = source, Parameters = bound, Start = start, End = end,
                TargetContext = targetContext
            };
            return layer with
            {
                Effects = layer.Effects.Add(instance),
                EffectRowOrder = layer.EffectRowOrder.IsEmpty ? [] : layer.EffectRowOrder.Insert(0, new(InstanceId: instance.Id))
            };
        });
        if (selection.Count != 0)
        {
            throw new KeyNotFoundException("The layer does not exist.");
        }
        return VerifyEffectInstanceEdit(document with { Layers = layers }, document, cancellationToken);
    }

    /// <summary>Modify the fixed parameters of an instance, while retaining the identity, source code, and content duration.</summary>
    public static ProjectDocument UpdateEffectInstance(ProjectDocument document, Guid layerId, Guid instanceId,
        ImmutableDictionary<string, EffectScriptParameterValue> parameters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return UpdateEffectInstances(document, [new(layerId, instanceId)], instance => instance with
        {
            Parameters = EffectScriptParameterBinder.Bind(EffectScriptParser.Parse(instance.Source), parameters)
        }, cancellationToken);
    }

    /// <summary>In a immutable transaction, the specified instance is updated. The identity cannot be changed, and any attempts to modify the target will result in an immediate rejection.</summary>
    public static ProjectDocument UpdateEffectInstances(ProjectDocument document, IReadOnlyCollection<EffectInstanceId> instances,
        Func<EffectInstance, EffectInstance> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return EditEffectInstances(document, instances, instance =>
        {
            var next = update(instance) ?? throw new InvalidOperationException("The effect update cannot return null.");
            if (next.Id != instance.Id)
            {
                throw new InvalidOperationException("Updating the effect instance does not change the stability flag.");
            }
            ArgumentNullException.ThrowIfNull(next.Parameters);
            return instance.Parameters.Count == next.Parameters.Count &&
                instance.Parameters.All(pair => next.Parameters.TryGetValue(pair.Key, out var value) && pair.Value == value) &&
                (next with { Parameters = instance.Parameters }) == instance ? instance : next;
        }, cancellationToken);
    }

    /// <summary>Set the positive duration of the instance within the clip content; requests exceeding the parent clip will be rejected entirely.</summary>
    public static ProjectDocument SetEffectInstanceTiming(ProjectDocument document, Guid layerId, Guid instanceId,
        MediaTime start, MediaTime end, CancellationToken cancellationToken = default)
    {
        return UpdateEffectInstances(document, [new(layerId, instanceId)], instance => instance with
        {
            Start = start, End = end
        }, cancellationToken);
    }

    /// <summary>Set the instance enablement status to disable the retention of source code, parameters, and stack positions.</summary>
    public static ProjectDocument SetEffectInstanceEnabled(ProjectDocument document, Guid layerId, Guid instanceId,
        bool isEnabled, CancellationToken cancellationToken = default)
    {
        return SetEffectInstanceEnabled(document, [new(layerId, instanceId)], isEnabled, cancellationToken);
    }

    /// <summary>Atomicly enabling or disabling a batch of instances does not alter any derived tracks or custom ranges.</summary>
    public static ProjectDocument SetEffectInstanceEnabled(ProjectDocument document, IReadOnlyCollection<EffectInstanceId> instances,
        bool isEnabled, CancellationToken cancellationToken = default)
    {
        return UpdateEffectInstances(document, instances, instance => instance with { IsEnabled = isEnabled }, cancellationToken);
    }

    /// <summary>Move the instance to the zero-based stack position specified in its corresponding clip. The relative order of other instances remains unchanged.</summary>
    public static ProjectDocument MoveEffectInstance(ProjectDocument document, Guid layerId, Guid instanceId,
        int newIndex, CancellationToken cancellationToken = default)
    {
        ProjectValidator.Validate(document);
        cancellationToken.ThrowIfCancellationRequested();
        var layer = document.Layers.FirstOrDefault(value => value.Id == layerId) ?? throw new KeyNotFoundException("The layer does not exist.");
        var oldIndex = FindEffectInstance(layer, instanceId);
        ArgumentOutOfRangeException.ThrowIfNegative(newIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(newIndex, layer.Effects.Length);
        if (oldIndex == newIndex)
        {
            return document;
        }
        var effects = layer.Effects.RemoveAt(oldIndex).Insert(newIndex, layer.Effects[oldIndex]);
        var subtitle = layer.SubtitleId is { } subtitleId ? document.Subtitles.Single(line => line.Id == subtitleId) : null;
        var next = layer with { Effects = effects, EffectRowOrder = ReplaceInstanceRowOrder(layer, subtitle, effects) };
        return VerifyEffectInstanceEdit(document with { Layers = document.Layers.Replace(layer, next) }, document, cancellationToken);
    }

    /// <summary>Only the specified effect instances are deleted, while the basic properties of the parent clip and original animation are retained.</summary>
    public static ProjectDocument RemoveEffectInstance(ProjectDocument document, Guid layerId, Guid instanceId,
        CancellationToken cancellationToken = default)
    {
        return RemoveEffectInstances(document, [new(layerId, instanceId)], cancellationToken);
    }

    /// <summary>Multiple instances are deleted as atoms; unknown clips or instance identities cause the entire batch to remain unchanged.</summary>
    public static ProjectDocument RemoveEffectInstances(ProjectDocument document, IReadOnlyCollection<EffectInstanceId> instances,
        CancellationToken cancellationToken = default)
    {
        return EditEffectInstances(document, instances, _ => null, cancellationToken);
    }

    internal static void ValidateEffectInstanceCompilation(ProjectDocument document, ProjectDocument? previous = null,
        CancellationToken cancellationToken = default)
    {
        if (!document.Layers.Any(layer => !layer.Effects.IsEmpty))
        {
            return;
        }
        var beforeLayers = previous?.Layers.ToDictionary(layer => layer.Id);
        var beforeSubtitles = previous?.Subtitles.ToDictionary(line => line.Id);
        var subtitles = document.Subtitles.ToDictionary(line => line.Id);
        foreach (var layer in document.Layers.Where(layer => !layer.Effects.IsEmpty))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var subtitle = layer.SubtitleId is { } id ? subtitles[id] : null;
            if (beforeLayers?.GetValueOrDefault(layer.Id) == layer &&
                (subtitle is null || beforeSubtitles?.GetValueOrDefault(subtitle.Id) == subtitle))
            {
                continue;
            }
            var rangeCount = subtitle?.AnimationRanges.Length ?? 0;
            var targets = layer.Tracks.Select(track => track.Target).ToHashSet();
            foreach (var instance in layer.Effects.Where(instance => instance.IsEnabled))
            {
                var compilation = EffectScriptCompiler.CompileInstance(EffectScriptParser.Parse(instance.Source), instance, layer, subtitle,
                    cancellationToken);
                rangeCount += compilation.Ranges.Length;
                targets.UnionWith(compilation.Channels.Select(channel => channel.Target));
                if (rangeCount > 256 || targets.Count(target => target.TextRangeId.HasValue ||
                        target.State != SubtitleAnimationState.NORMAL) > 8192)
                {
                    throw new EffectScriptException("The stack of effect instances exceeds the character limit or the animation target budget.");
                }
            }
        }
    }

    private static ProjectDocument EditEffectInstances(ProjectDocument document, IReadOnlyCollection<EffectInstanceId> instances,
        Func<EffectInstance, EffectInstance?> update, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instances);
        cancellationToken.ThrowIfCancellationRequested();
        ProjectValidator.Validate(document);
        var remaining = instances.ToHashSet();
        if (remaining.Any(id => id is null || id.LayerId == Guid.Empty || id.InstanceId == Guid.Empty))
        {
            throw new ArgumentException("The target identifier for the effect instance is invalid.", nameof(instances));
        }
        if (remaining.Count == 0)
        {
            return document;
        }
        var layers = MapTrackLayers(document.Layers, layer =>
        {
            var effects = layer.Effects.Select(instance =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return remaining.Remove(new(layer.Id, instance.Id)) ? update(instance) : instance;
            }).Where(instance => instance is not null).Select(instance => instance!).ToImmutableArray();
            return effects.SequenceEqual(layer.Effects) ? layer : layer with { Effects = effects };
        });
        if (remaining.Count != 0)
        {
            throw new KeyNotFoundException("The effect instance does not exist.");
        }
        return layers == document.Layers ? document :
            VerifyEffectInstanceEdit(document with { Layers = layers }, document, cancellationToken);
    }

    private static int FindEffectInstance(ProjectLayer layer, Guid instanceId)
    {
        for (var index = 0; index < layer.Effects.Length; index++)
        {
            if (layer.Effects[index].Id == instanceId)
            {
                return index;
            }
        }
        throw new KeyNotFoundException("The effect instance does not exist.");
    }

    private static ProjectDocument VerifyEffectInstanceEdit(ProjectDocument document, ProjectDocument previous,
        CancellationToken cancellationToken)
    {
        ProjectValidator.Validate(document);
        ValidateEffectInstanceCompilation(document, previous, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }
}
