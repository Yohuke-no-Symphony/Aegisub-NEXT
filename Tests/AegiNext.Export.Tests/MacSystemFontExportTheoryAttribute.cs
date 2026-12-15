namespace AegiNext.Export.Tests;

/// <summary>On the macOS host equipped with media tools, a real worker backtrack for installing system fonts is available.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MacSystemFontExportTheoryAttribute : TheoryAttribute
{
    /// <summary>Continue to use the real export environment for inspection, and limit the verification platform for the fonts used in this round of systems.</summary>
    public MacSystemFontExportTheoryAttribute()
    {
        Skip = OperatingSystem.IsMacOS()
            ? new ExportTheoryAttribute().Skip
            : "Export verification for system font fallback with Chinese text and ZWJ emoji is limited to macOS.";
    }
}
