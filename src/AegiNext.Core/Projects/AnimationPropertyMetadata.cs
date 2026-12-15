using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>Stable dimensions of animation properties, names of components, and their value ranges; does not include dependencies related to the interface or localization settings.</summary>
public static class AnimationPropertyMetadata
{
    private const int MAXIMUM_TRACK_ENTRIES_PER_COMPONENT = 10000;

    /// <summary>Returns the order of all properties available in the panel and scripts, excluding those that are no longer used.</summary>
    public static ImmutableArray<AnimationProperty> CurrentProperties { get; } =
    [
        AnimationProperty.POSITION, AnimationProperty.SCALE, AnimationProperty.ROTATION_3D, AnimationProperty.OPACITY,
        AnimationProperty.FILL, AnimationProperty.STROKE, AnimationProperty.STROKE_WIDTH, AnimationProperty.BLUR,
        AnimationProperty.PATH_PROGRESS, AnimationProperty.MASK_RECTANGLE_TOP_LEFT,
        AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT, AnimationProperty.MASK_POSITION, AnimationProperty.MASK_SCALE,
        AnimationProperty.MASK_ROTATION, AnimationProperty.MASK_NODE_POSITION, AnimationProperty.MASK_NODE_IN_HANDLE,
        AnimationProperty.MASK_NODE_OUT_HANDLE, AnimationProperty.LETTER_SPACING, AnimationProperty.FILL_BLUR,
        AnimationProperty.STROKE_BLUR, AnimationProperty.FONT_SIZE, AnimationProperty.SHADOW_OFFSET,
        AnimationProperty.SHADOW_BLUR, AnimationProperty.SHADOW_COLOR,
        AnimationProperty.PERSPECTIVE_DISTANCE
    ];

    /// <summary>Obtain the value type of a stable attribute. The old component attributes will still be returned as scalars for explicit migration purposes.</summary>
    public static AnimationValueKind GetValueKind(AnimationProperty property) => property switch
    {
        AnimationProperty.POSITION or AnimationProperty.SCALE or AnimationProperty.MASK_RECTANGLE_TOP_LEFT or
            AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT or AnimationProperty.MASK_POSITION or AnimationProperty.MASK_SCALE or
            AnimationProperty.MASK_NODE_POSITION or AnimationProperty.MASK_NODE_IN_HANDLE or
            AnimationProperty.MASK_NODE_OUT_HANDLE or AnimationProperty.SHADOW_OFFSET => AnimationValueKind.VECTOR,
        AnimationProperty.FILL or AnimationProperty.STROKE or AnimationProperty.SHADOW_COLOR => AnimationValueKind.COLOR,
        AnimationProperty.ROTATION_3D => AnimationValueKind.VECTOR3,
        _ when Enum.IsDefined(property) => AnimationValueKind.SCALAR,
        _ => throw new ArgumentOutOfRangeException(nameof(property))
    };

    /// <summary>Gets the number of attribute components.</summary>
    public static int GetComponentCount(AnimationProperty property) => GetValueKind(property) switch
    {
        AnimationValueKind.VECTOR => 2,
        AnimationValueKind.VECTOR3 => 3,
        AnimationValueKind.COLOR => 4,
        _ => 1
    };

    /// <summary>Get the upper limit of the number of keyframes or ordered transform operations for a complete property track.</summary>
    public static int GetMaximumTrackEntries(AnimationProperty property)
    {
        return MAXIMUM_TRACK_ENTRIES_PER_COMPONENT * GetComponentCount(property);
    }

    /// <summary>Obtain a stable name for the component. For scalar properties, return an empty name.</summary>
    public static string GetComponentName(AnimationProperty property, int component = 0)
    {
        ValidateComponent(property, component);
        return GetValueKind(property) switch
        {
            AnimationValueKind.VECTOR => component == 0 ? "X" : "Y",
            AnimationValueKind.VECTOR3 => component switch { 0 => "X", 1 => "Y", _ => "Z" },
            AnimationValueKind.COLOR => component switch { 0 => "R", 1 => "G", 2 => "B", _ => "A" },
            _ => string.Empty
        };
    }

    /// <summary>Get the minimum value allowed for components.</summary>
    public static double GetMinimum(AnimationProperty property, int component = 0)
    {
        ValidateComponent(property, component);
        return property switch
        {
            AnimationProperty.FILL or AnimationProperty.STROKE or AnimationProperty.SHADOW_COLOR => component == 3 ? 0 : -65504,
            AnimationProperty.OPACITY or AnimationProperty.FILL_ALPHA or AnimationProperty.STROKE_ALPHA or
                AnimationProperty.PATH_PROGRESS or AnimationProperty.BLUR or AnimationProperty.STROKE_WIDTH or
                AnimationProperty.FILL_BLUR or AnimationProperty.STROKE_BLUR or AnimationProperty.SHADOW_BLUR => 0,
            AnimationProperty.FONT_SIZE => 0.01,
            AnimationProperty.PERSPECTIVE_DISTANCE => SceneProjection.MIN_DISTANCE,
            AnimationProperty.LETTER_SPACING => -4096,
            AnimationProperty.SCALE or AnimationProperty.SCALE_X or AnimationProperty.SCALE_Y or AnimationProperty.MASK_SCALE => -10000,
            AnimationProperty.FILL_RED or AnimationProperty.FILL_GREEN or AnimationProperty.FILL_BLUE or
                AnimationProperty.STROKE_RED or AnimationProperty.STROKE_GREEN or AnimationProperty.STROKE_BLUE => -65504,
            _ => -1e9
        };
    }

    /// <summary>Get the maximum value allowed for components.</summary>
    public static double GetMaximum(AnimationProperty property, int component = 0)
    {
        ValidateComponent(property, component);
        return property switch
        {
            AnimationProperty.FILL or AnimationProperty.STROKE or AnimationProperty.SHADOW_COLOR => component == 3 ? 1 : 65504,
            AnimationProperty.OPACITY or AnimationProperty.FILL_ALPHA or AnimationProperty.STROKE_ALPHA or AnimationProperty.PATH_PROGRESS => 1,
            AnimationProperty.BLUR or AnimationProperty.FILL_BLUR or AnimationProperty.STROKE_BLUR or AnimationProperty.SHADOW_BLUR => 512,
            AnimationProperty.STROKE_WIDTH or AnimationProperty.LETTER_SPACING or AnimationProperty.FONT_SIZE => 4096,
            AnimationProperty.SCALE or AnimationProperty.SCALE_X or AnimationProperty.SCALE_Y or AnimationProperty.MASK_SCALE => 10000,
            AnimationProperty.FILL_RED or AnimationProperty.FILL_GREEN or AnimationProperty.FILL_BLUE or
                AnimationProperty.STROKE_RED or AnimationProperty.STROKE_GREEN or AnimationProperty.STROKE_BLUE => 65504,
            _ => 1e9
        };
    }

    /// <summary>Determine whether it is a component attribute that should be loaded or migrated when applying old presets.</summary>
    public static bool IsLegacyComponent(AnimationProperty property) => property is
        AnimationProperty.POSITION_X or AnimationProperty.POSITION_Y or AnimationProperty.SCALE_X or AnimationProperty.SCALE_Y or
        AnimationProperty.FILL_RED or AnimationProperty.FILL_GREEN or AnimationProperty.FILL_BLUE or AnimationProperty.FILL_ALPHA or
        AnimationProperty.STROKE_RED or AnimationProperty.STROKE_GREEN or AnimationProperty.STROKE_BLUE or AnimationProperty.STROKE_ALPHA;

    /// <summary>Determine whether it is a geometric or independent transform attribute for cutting the mask.</summary>
    public static bool IsMaskProperty(AnimationProperty property) => property is >= AnimationProperty.MASK_RECTANGLE_TOP_LEFT and <= AnimationProperty.MASK_NODE_OUT_HANDLE;

    /// <summary>Determine whether the animation properties are only applicable to subtitle styles.</summary>
    public static bool IsSubtitleOnlyProperty(AnimationProperty property) => property is
        AnimationProperty.LETTER_SPACING or AnimationProperty.FILL_BLUR or AnimationProperty.STROKE_BLUR or
        AnimationProperty.FONT_SIZE or AnimationProperty.SHADOW_OFFSET or AnimationProperty.SHADOW_BLUR or AnimationProperty.SHADOW_COLOR;

    /// <summary>Determine whether it can act on independent text ranges; the position indicates the local offset after typesetting, and a combined blur still belongs to the entire layer.</summary>
    public static bool IsTextRangeProperty(AnimationProperty property) => property is
        AnimationProperty.FONT_SIZE or AnimationProperty.LETTER_SPACING or AnimationProperty.FILL or AnimationProperty.STROKE or
        AnimationProperty.STROKE_WIDTH or AnimationProperty.FILL_BLUR or AnimationProperty.STROKE_BLUR or
        AnimationProperty.SHADOW_OFFSET or AnimationProperty.SHADOW_BLUR or AnimationProperty.SHADOW_COLOR or
        AnimationProperty.POSITION or AnimationProperty.SCALE or AnimationProperty.ROTATION or
        AnimationProperty.ROTATION_X or AnimationProperty.ROTATION_Y or AnimationProperty.ROTATION_3D or AnimationProperty.PERSPECTIVE_DISTANCE;

    /// <summary>Determine whether the drawing attributes can act independently before singing and in the highlight state.</summary>
    public static bool IsSubtitleVisualProperty(AnimationProperty property) => property is
        AnimationProperty.FILL or AnimationProperty.STROKE or AnimationProperty.STROKE_WIDTH or
        AnimationProperty.FILL_BLUR or AnimationProperty.STROKE_BLUR or AnimationProperty.SHADOW_OFFSET or
        AnimationProperty.SHADOW_BLUR or AnimationProperty.SHADOW_COLOR;

    /// <summary>Determine whether it is necessary to include the deformation attributes of stable nodes.</summary>
    public static bool IsNodeProperty(AnimationProperty property) => property is
        AnimationProperty.MASK_NODE_POSITION or AnimationProperty.MASK_NODE_IN_HANDLE or AnimationProperty.MASK_NODE_OUT_HANDLE;

    /// <summary>Obtain the old component attributes corresponding to the complete properties. The order of these attributes is the same as that of their values.</summary>
    public static ImmutableArray<AnimationProperty> GetLegacyComponents(AnimationProperty property) => property switch
    {
        AnimationProperty.POSITION => [AnimationProperty.POSITION_X, AnimationProperty.POSITION_Y],
        AnimationProperty.SCALE => [AnimationProperty.SCALE_X, AnimationProperty.SCALE_Y],
        AnimationProperty.FILL => [AnimationProperty.FILL_RED, AnimationProperty.FILL_GREEN, AnimationProperty.FILL_BLUE, AnimationProperty.FILL_ALPHA],
        AnimationProperty.STROKE => [AnimationProperty.STROKE_RED, AnimationProperty.STROKE_GREEN, AnimationProperty.STROKE_BLUE, AnimationProperty.STROKE_ALPHA],
        AnimationProperty.ROTATION_3D => [AnimationProperty.ROTATION_X, AnimationProperty.ROTATION_Y, AnimationProperty.ROTATION],
        _ => []
    };

    private static void ValidateComponent(AnimationProperty property, int component)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(component);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(component, GetComponentCount(property));
    }
}
