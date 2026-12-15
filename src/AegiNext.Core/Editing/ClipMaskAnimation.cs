using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>The base values, topological identities, and immutable geometric editing of the mask track are shared by workbenches, scripts, and evaluators.</summary>
public static class ClipMaskAnimation
{
    /// <summary>Determine whether there is a node deformation track in the clip. If so, the contour and the connection between nodes remain fixed.</summary>
    public static bool IsTopologyLocked(ProjectLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return layer.Tracks.Any(track => AnimationPropertyMetadata.IsNodeProperty(track.Property));
    }

    /// <summary>The comparison involves types, contours, the order of nodes, and identities. Geometric values are not considered in the topology comparison process.</summary>
    public static bool HasSameTopology(ClipMask? first, ClipMask? second)
    {
        if (ReferenceEquals(first, second))
        {
            return true;
        }

        if (first is RectangleClipMask && second is RectangleClipMask)
        {
            return true;
        }

        if (first is not VectorClipMask a || second is not VectorClipMask b || a.Contours.Length != b.Contours.Length)
        {
            return false;
        }

        for (var index = 0; index < a.Contours.Length; index++)
        {
            if (a.Contours[index].Id != b.Contours[index].Id ||
                !a.Contours[index].Nodes.Select(node => node.Id).SequenceEqual(b.Contours[index].Nodes.Select(node => node.Id)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The base values for the complete target are obtained from static geometry data. Any shapes or nodes that do not exist result in a clear failure.</summary>
    public static AnimationValue GetBaseValue(ClipMask mask, AnimationTrackTarget target)
    {
        ArgumentNullException.ThrowIfNull(mask);
        ValidateIdentity(target);
        return target.Property switch
        {
            AnimationProperty.MASK_RECTANGLE_TOP_LEFT when mask is RectangleClipMask rectangle => rectangle.TopLeft,
            AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT when mask is RectangleClipMask rectangle => rectangle.BottomRight,
            AnimationProperty.MASK_POSITION => mask.Transform.Position,
            AnimationProperty.MASK_SCALE => mask.Transform.Scale,
            AnimationProperty.MASK_ROTATION => mask.Transform.Rotation,
            AnimationProperty.MASK_NODE_POSITION => FindNode(mask, target).Position,
            AnimationProperty.MASK_NODE_IN_HANDLE => FindNode(mask, target).InHandle,
            AnimationProperty.MASK_NODE_OUT_HANDLE => FindNode(mask, target).OutHandle,
            _ => throw new InvalidDataException("The shape of the mask does not match the animated target.")
        };
    }

    /// <summary>Replace the base value of the entire target, while retaining all stable identities, native positioning, and fixed reference frames.</summary>
    public static ClipMask SetBaseValue(ClipMask mask, AnimationTrackTarget target, AnimationValue value)
    {
        var current = GetBaseValue(mask, target);
        if (current.Kind != value.Kind)
        {
            throw new InvalidDataException("The target and value dimensions of the mask animation do not match.");
        }

        if (current == value)
        {
            return mask;
        }

        return target.Property switch
        {
            AnimationProperty.MASK_RECTANGLE_TOP_LEFT => ((RectangleClipMask)mask) with { TopLeft = value.Vector },
            AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT => ((RectangleClipMask)mask) with { BottomRight = value.Vector },
            AnimationProperty.MASK_POSITION => mask with { Transform = mask.Transform with { Position = value.Vector } },
            AnimationProperty.MASK_SCALE => mask with { Transform = mask.Transform with { Scale = value.Vector } },
            AnimationProperty.MASK_ROTATION => mask with { Transform = mask.Transform with { Rotation = value.Scalar } },
            _ => EditNode((VectorClipMask)mask, target, value.Vector)
        };
    }

    private static void ValidateIdentity(AnimationTrackTarget target)
    {
        if (!AnimationPropertyMetadata.IsMaskProperty(target.Property) ||
            AnimationPropertyMetadata.IsNodeProperty(target.Property) != target.NodeId.HasValue || target.NodeId == Guid.Empty)
        {
            throw new InvalidDataException("The target identity for this mask animation is invalid.");
        }
    }

    private static MaskNode FindNode(ClipMask mask, AnimationTrackTarget target)
    {
        if (mask is VectorClipMask vector)
        {
            foreach (var contour in vector.Contours)
            {
                foreach (var node in contour.Nodes)
                {
                    if (node.Id == target.NodeId)
                    {
                        return node;
                    }
                }
            }
        }

        throw new InvalidDataException($"The target node for the mask animation does not exist: {target.NodeId}.");
    }

    private static VectorClipMask EditNode(VectorClipMask mask, AnimationTrackTarget target, ScenePoint value)
    {
        return mask with
        {
            Contours = mask.Contours.Select(contour => contour.Nodes.Any(node => node.Id == target.NodeId) ? contour with
            {
                Nodes = contour.Nodes.Select(node => node.Id != target.NodeId ? node : target.Property switch
                {
                    AnimationProperty.MASK_NODE_POSITION => node with { Position = value },
                    AnimationProperty.MASK_NODE_IN_HANDLE => node with { InHandle = value },
                    AnimationProperty.MASK_NODE_OUT_HANDLE => node with { OutHandle = value },
                    _ => throw new InvalidDataException("Unknown mask node properties.")
                }).ToImmutableArray()
            } : contour).ToImmutableArray()
        };
    }
}
