namespace AegiNext.Core.Projects;

/// <summary>The validation of the identity of the animation target, as well as the subtitle, text range, and mask attribution, is provided for precise editing and sharing across project boundaries.</summary>
public static class SubtitleAnimationTargetValidation
{
    /// <summary>Verifying the complete target identity, without relying on the existence of entities.</summary>
    public static void ValidateIdentity(AnimationTrackTarget target)
    {
        if (!Enum.IsDefined(target.Property) || AnimationPropertyMetadata.IsLegacyComponent(target.Property) ||
            !Enum.IsDefined(target.State) || target.NodeId == Guid.Empty || target.TextRangeId == Guid.Empty ||
            target.NodeId.HasValue && target.TextRangeId.HasValue ||
            AnimationPropertyMetadata.IsNodeProperty(target.Property) != target.NodeId.HasValue ||
            target.TextRangeId.HasValue && !AnimationPropertyMetadata.IsTextRangeProperty(target.Property) ||
            target.State != SubtitleAnimationState.NORMAL && !AnimationPropertyMetadata.IsSubtitleVisualProperty(target.Property))
        {
            throw new InvalidDataException("The animation target property, node, text range, or drawing state is invalid.");
        }
    }

    /// <summary>Verify that the subtitles within the scope or mask referenced by the target edit are genuine. Only explicit unbound modes allow for ranges that have not yet been resolved.</summary>
    public static void Validate(AnimationTrackTarget target, SubtitleLine? subtitle = null, ClipMask? mask = null,
        bool allowUnboundTextRange = false)
    {
        ValidateIdentity(target);
        if ((target.TextRangeId.HasValue || target.State != SubtitleAnimationState.NORMAL ||
            AnimationPropertyMetadata.IsSubtitleOnlyProperty(target.Property)) && subtitle is null && !allowUnboundTextRange)
        {
            throw new InvalidDataException("The subtitle animation target is missing its owning subtitle.");
        }
        if (target.TextRangeId is { } rangeId && !allowUnboundTextRange &&
            !subtitle!.AnimationRanges.Any(range => range.Id == rangeId))
        {
            throw new InvalidDataException("The text animation range does not belong to the current subtitle.");
        }
        if (!AnimationPropertyMetadata.IsMaskProperty(target.Property))
        {
            return;
        }
        if (mask is null || target.Property is AnimationProperty.MASK_RECTANGLE_TOP_LEFT or AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT &&
            mask is not RectangleClipMask || target.NodeId is { } nodeId &&
            (mask is not VectorClipMask vector || !vector.Contours.Any(contour => contour.Nodes.Any(node => node.Id == nodeId))))
        {
            throw new InvalidDataException("The mask animation target is missing its geometry or node.");
        }
    }
}
