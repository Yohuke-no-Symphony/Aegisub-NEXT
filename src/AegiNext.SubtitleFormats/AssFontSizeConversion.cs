using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

internal sealed class AssFontSizeConversion(IAssFontSizeResolver resolver)
{
    private const double ASS_ROUNDING_TOLERANCE = 1e-9;
    private readonly Dictionary<(string Family, SubtitleFontVariant? Variant, Guid? AssetId, bool Bold, bool Italic), double?> scales = [];

    internal double? ResolveScale(SubtitleStyle style)
    {
        var key = (style.FontFamily, style.FontVariant, style.FontAssetId, style.Bold, style.Italic);
        if (!scales.TryGetValue(key, out var scale))
        {
            var candidate = resolver.ResolveScale(style);
            scale = candidate is { } value && double.IsFinite(value) && value > 0 ? candidate : null;
            scales.Add(key, scale);
        }
        return scale;
    }

    internal bool RequiresFallback(SubtitleStyle style, string text) =>
        !string.IsNullOrWhiteSpace(text) && ResolveScale(style).HasValue && resolver.HasAllGlyphs(style, text) == false;

    internal static string MissingMetricsMessage(string family) =>
        $"Font size could not be converted for '{family}' because its font metrics are unavailable. The original font size was used.";

    internal static void ValidateSourceStyle(SubtitleStyle style, bool convertFontSize)
    {
        ProjectValidator.ValidateSubtitleStyle(convertFontSize && double.IsFinite(style.FontSize) && style.FontSize > 0
            ? style with { FontSize = 1 } : style);
    }

    internal static double ToNativeSize(double sourceSize, double scale)
    {
        var converted = sourceSize * scale;
        if (!double.IsFinite(converted))
        {
            return converted;
        }
        var inRange = Math.Clamp(converted, AnimationPropertyMetadata.GetMinimum(AnimationProperty.FONT_SIZE),
            AnimationPropertyMetadata.GetMaximum(AnimationProperty.FONT_SIZE));
        return Math.Abs(converted - inRange) <= scale * ASS_ROUNDING_TOLERANCE ? inRange : converted;
    }
}
