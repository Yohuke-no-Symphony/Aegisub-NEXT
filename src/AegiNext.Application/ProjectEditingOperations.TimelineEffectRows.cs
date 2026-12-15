using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Move a complete animation row from top to bottom visually; empty anchors indicate the end, and the relative order of instances is synchronized to the evaluation stack.</summary>
    public static ProjectDocument MoveTimelineEffectRow(ProjectDocument document, Guid layerId,
        TimelineEffectRowIdentity id, TimelineEffectRowIdentity? beforeId)
    {
        ArgumentNullException.ThrowIfNull(id);
        id.Validate();
        beforeId?.Validate();
        ProjectValidator.Validate(document);
        var layer = document.Layers.FirstOrDefault(value => value.Id == layerId) ?? throw new KeyNotFoundException("The clip does not exist.");
        var subtitle = layer.SubtitleId is { } subtitleId ? document.Subtitles.Single(line => line.Id == subtitleId) : null;
        var rows = TimelineEffectRowOrdering.GetOrder(layer, subtitle);
        var source = rows.IndexOf(id);
        var before = beforeId is null ? rows.Length : rows.IndexOf(beforeId);
        if (source < 0 || before < 0)
        {
            throw new KeyNotFoundException("The animation clip or inserted anchor does not exist in the specified clip.");
        }
        var destination = before > source ? before - 1 : before;
        if (destination == source)
        {
            return document;
        }
        var order = rows.RemoveAt(source).Insert(destination, id);
        var effects = layer.Effects.ToDictionary(instance => instance.Id);
        var reordered = order.Where(identity => identity.InstanceId.HasValue).Reverse()
            .Select(identity => effects[identity.InstanceId!.Value]).ToImmutableArray();
        var next = layer with
        {
            EffectRowOrder = order,
            Effects = reordered.SequenceEqual(layer.Effects) ? layer.Effects : reordered
        };
        return VerifyEffectInstanceEdit(document with { Layers = document.Layers.Replace(layer, next) }, document, default);
    }
}
