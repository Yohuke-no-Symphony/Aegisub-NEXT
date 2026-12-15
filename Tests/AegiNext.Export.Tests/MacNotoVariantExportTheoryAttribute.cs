using SkiaSharp;

namespace AegiNext.Export.Tests;

/// <summary>Limit the use of media tools, platforms, and independent/variable Noto fonts that are exported for acceptance.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MacNotoVariantExportTheoryAttribute : TheoryAttribute
{
    private const uint FVAR_TAG = 0x66766172;

    /// <summary>When the acceptance environment is not available, it should be explicitly skipped. Do not consider the results of font fallback as evidence for naming variants.</summary>
    public MacNotoVariantExportTheoryAttribute()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Skip = "The true export acceptance criteria for the Noto naming variant of the system is specified in macOS. The Windows font backend was not accepted in this test.";
            return;
        }

        Skip = new ExportTheoryAttribute().Skip;
        if (Skip is not null)
        {
            return;
        }

        var manager = SKFontManager.Default;
        var installed = manager.GetFontFamilies().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!installed.IsSupersetOf(["Noto Sans SC", "Noto Serif SC"]))
        {
            Skip = "The export of real variants requires that Noto Sans SC and Noto Serif SC be installed.";
            return;
        }

        if (!HasFontSource(manager, "Noto Sans SC", variable: false) ||
            !HasFontSource(manager, "Noto Serif SC", variable: true) ||
            HasFontSource(manager, "Noto Serif SC", variable: false))
        {
            Skip = "For the export of real variants, it is necessary to use Noto Sans SC with independent character weights, and Noto Serif SC, which only supports variable fonts.";
        }
    }

    private static bool HasFontSource(SKFontManager manager, string family, bool variable)
    {
        using var styles = manager.GetFontStyles(family);
        for (var index = 0; index < styles.Count; index++)
        {
            using var typeface = styles.CreateTypeface(index);
            if (typeface is not null && (typeface.GetTableSize(FVAR_TAG) > 0) == variable)
            {
                return true;
            }
        }

        return false;
    }
}
