using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Add or update the ordered transforms by pressing the stabilize button; the array positions determine the evaluation order, and overwriting keyframes of tracks is not allowed.</summary>
    public void SetAnimationTransform(Guid layerId, AnimationTrackTarget target, AnimationValue initialValue,
        AnimationTransformOperation operation, int? index = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        UpdateLayer(layerId, layer =>
        {
            var existing = layer.Tracks.FirstOrDefault(track => track.Target == target);
            if (existing is not null && !existing.IsOrdered)
            {
                throw new InvalidOperationException("Keyframes of a track must be explicitly cleared and cannot be implicitly replaced with ordered transforms.");
            }

            var operations = (existing?.Transforms ?? []).ToBuilder();
            var oldIndex = FindOperationIndex(operations, operation.Id);
            if (oldIndex >= 0)
            {
                operations[oldIndex] = operation;
            }
            else
            {
                operations.Add(operation);
                oldIndex = operations.Count - 1;
            }

            if (index is { } destination)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(destination);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(destination, operations.Count);
                operations.RemoveAt(oldIndex);
                operations.Insert(destination, operation);
            }

            var transforms = operations.ToImmutable();
            if (existing?.InitialValue == initialValue && transforms.SequenceEqual(existing.Transforms))
            {
                return layer;
            }

            var next = new AnimationTrack(target, []) { InitialValue = initialValue, Transforms = transforms };
            return layer with { Tracks = layer.Tracks.Where(track => track.Target != target).Append(next).ToImmutableArray() };
        });
    }

    /// <summary>Delete the ordered transform according to the stability flag; deleting the last operation also removes that track.</summary>
    public void RemoveAnimationTransform(Guid layerId, AnimationTrackTarget target, Guid operationId)
    {
        UpdateLayer(layerId, layer =>
        {
            var track = GetOrderedTrack(layer, target);
            var index = FindOperationIndex(track.Transforms.ToBuilder(), operationId);
            if (index < 0)
            {
                throw new KeyNotFoundException("There are no ordered transform operations.");
            }

            var remaining = track.Transforms.RemoveAt(index);
            var tracks = layer.Tracks.Where(value => value.Target != target);
            return layer with { Tracks = (remaining.IsEmpty ? tracks : tracks.Append(track with { Transforms = remaining })).ToImmutableArray() };
        });
    }

    /// <summary>Modify the order of the ordered array according to the stability flag, without changing the time, index, or target value.</summary>
    public void MoveAnimationTransform(Guid layerId, AnimationTrackTarget target, Guid operationId, int index)
    {
        UpdateLayer(layerId, layer =>
        {
            var track = GetOrderedTrack(layer, target);
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, track.Transforms.Length);
            var operations = track.Transforms.ToBuilder();
            var oldIndex = FindOperationIndex(operations, operationId);
            if (oldIndex < 0)
            {
                throw new KeyNotFoundException("There are no ordered transform operations.");
            }

            if (oldIndex == index)
            {
                return layer;
            }

            var operation = operations[oldIndex];
            operations.RemoveAt(oldIndex);
            operations.Insert(index, operation);
            var next = track with { Transforms = operations.ToImmutable() };
            return layer with { Tracks = layer.Tracks.Select(value => value.Target == target ? next : value).ToImmutableArray() };
        });
    }

    private static AnimationTrack GetOrderedTrack(ProjectLayer layer, AnimationTrackTarget target)
    {
        var track = layer.Tracks.FirstOrDefault(value => value.Target == target) ?? throw new KeyNotFoundException("The animation target does not exist.");
        return track.IsOrdered ? track : throw new InvalidOperationException("The target track uses regular keyframes.");
    }

    private static int FindOperationIndex(ImmutableArray<AnimationTransformOperation>.Builder operations, Guid id)
    {
        for (var index = 0; index < operations.Count; index++)
        {
            if (operations[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }
}
