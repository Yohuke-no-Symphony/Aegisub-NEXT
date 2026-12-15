using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>The shared mapping between declarative properties and universal animation properties, along with the syntax for editors.</summary>
public static class EffectScriptPropertyMetadata
{
    public static ImmutableArray<string> PropertyNames { get; } =
    [
        "position", "scale", "rotation", "opacity", "blur", "stroke-width", "path-progress", "fill", "stroke",
        "mask-rectangle-top-left", "mask-rectangle-bottom-right", "mask-position", "mask-scale", "mask-rotation",
        "mask-node(1,1).position", "mask-node(1,1).in-handle", "mask-node(1,1).out-handle",
        "letter-spacing", "fill-blur", "stroke-blur", "font-size", "shadow-offset", "shadow-blur", "shadow-color",
        "rotation-x", "rotation-y", "perspective-distance"
    ];

    /// <summary>The syntax and existence of attribute names in the editor are verified by the parser and compiler. The sequence numbers of nodes are also validated accordingly.</summary>
    public static bool TryGetProperty(string name, out EffectScriptProperty property)
    {
        var index = PropertyNames.IndexOf(name);
        if (index >= 0)
        {
            property = (EffectScriptProperty)index;
            return true;
        }

        if (name.StartsWith("mask-node(", StringComparison.Ordinal))
        {
            foreach (var (suffix, value) in new[]
            {
                (".position", EffectScriptProperty.MASK_NODE_POSITION),
                (".in-handle", EffectScriptProperty.MASK_NODE_IN_HANDLE),
                (".out-handle", EffectScriptProperty.MASK_NODE_OUT_HANDLE)
            })
            {
                if (name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    property = value;
                    return true;
                }
            }
        }

        property = default;
        return false;
    }

    /// <summary>Returns the persistent animation properties corresponding to the complete script attributes.</summary>
    public static AnimationProperty GetAnimationProperty(EffectScriptProperty property) => property switch
    {
        EffectScriptProperty.POSITION => AnimationProperty.POSITION,
        EffectScriptProperty.SCALE => AnimationProperty.SCALE,
        EffectScriptProperty.ROTATION => AnimationProperty.ROTATION,
        EffectScriptProperty.ROTATION_X => AnimationProperty.ROTATION_X,
        EffectScriptProperty.ROTATION_Y => AnimationProperty.ROTATION_Y,
        EffectScriptProperty.PERSPECTIVE_DISTANCE => AnimationProperty.PERSPECTIVE_DISTANCE,
        EffectScriptProperty.OPACITY => AnimationProperty.OPACITY,
        EffectScriptProperty.BLUR => AnimationProperty.BLUR,
        EffectScriptProperty.STROKE_WIDTH => AnimationProperty.STROKE_WIDTH,
        EffectScriptProperty.PATH_PROGRESS => AnimationProperty.PATH_PROGRESS,
        EffectScriptProperty.FILL => AnimationProperty.FILL,
        EffectScriptProperty.STROKE => AnimationProperty.STROKE,
        EffectScriptProperty.MASK_RECTANGLE_TOP_LEFT => AnimationProperty.MASK_RECTANGLE_TOP_LEFT,
        EffectScriptProperty.MASK_RECTANGLE_BOTTOM_RIGHT => AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT,
        EffectScriptProperty.MASK_POSITION => AnimationProperty.MASK_POSITION,
        EffectScriptProperty.MASK_SCALE => AnimationProperty.MASK_SCALE,
        EffectScriptProperty.MASK_ROTATION => AnimationProperty.MASK_ROTATION,
        EffectScriptProperty.MASK_NODE_POSITION => AnimationProperty.MASK_NODE_POSITION,
        EffectScriptProperty.MASK_NODE_IN_HANDLE => AnimationProperty.MASK_NODE_IN_HANDLE,
        EffectScriptProperty.MASK_NODE_OUT_HANDLE => AnimationProperty.MASK_NODE_OUT_HANDLE,
        EffectScriptProperty.LETTER_SPACING => AnimationProperty.LETTER_SPACING,
        EffectScriptProperty.FILL_BLUR => AnimationProperty.FILL_BLUR,
        EffectScriptProperty.STROKE_BLUR => AnimationProperty.STROKE_BLUR,
        EffectScriptProperty.FONT_SIZE => AnimationProperty.FONT_SIZE,
        EffectScriptProperty.SHADOW_OFFSET => AnimationProperty.SHADOW_OFFSET,
        EffectScriptProperty.SHADOW_BLUR => AnimationProperty.SHADOW_BLUR,
        EffectScriptProperty.SHADOW_COLOR => AnimationProperty.SHADOW_COLOR,
        _ => throw new ArgumentOutOfRangeException(nameof(property))
    };
}
