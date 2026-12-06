using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

internal sealed class AssExportFontSizes(IAssFontSizeResolver resolver,
    ImmutableArray<SubtitleFormatDiagnostic>.Builder diagnostics)
{
    private readonly AssFontSizeConversion conversion = new(resolver);
    private readonly HashSet<(Guid Subtitle, string Family, string Code)> reported = [];
    private readonly HashSet<Guid> checkedSubtitles = [];

    internal bool BeginGlyphCheck(Guid subtitleId) => checkedSubtitles.Add(subtitleId);

    internal double GetMultiplier(SubtitleStyle style, Guid subtitleId)
    {
        if (conversion.ResolveScale(style) is { } scale && double.IsFinite(1 / scale))
        {
            return 1 / scale;
        }
        Report(subtitleId, style.FontFamily, "Ass.FontSizeMetricsUnavailable",
            AssFontSizeConversion.MissingMetricsMessage(style.FontFamily));
        return 1;
    }

    internal void CheckGlyphs(SubtitleStyle style, string text, Guid subtitleId)
    {
        if (conversion.RequiresFallback(style, text))
        {
            Report(subtitleId, style.FontFamily, "Ass.FontSizeFontFallback",
                $"Font '{style.FontFamily}' does not cover all characters. Font size was converted using the requested font; fallback glyphs may appear at a different size.");
        }
    }

    private void Report(Guid subtitleId, string family, string code, string message)
    {
        if (reported.Add((subtitleId, family, code)))
        {
            diagnostics.Add(new(code, message, SubtitleId: subtitleId) { FontFamily = family });
        }
    }
}
