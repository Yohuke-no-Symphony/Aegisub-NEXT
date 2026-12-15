using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The complete semantic value of the font field, distinguishing between common family names and system-defined variants.</summary>
public readonly record struct FontSelection
{
    /// <summary>Create a family or choose a variant name. The system will then select the directory provided by the host for confirmation.</summary>
    public FontSelection(string familyName, SubtitleFontVariant? variant = null, bool isSystemFont = false)
    {
        ArgumentNullException.ThrowIfNull(familyName);
        FamilyName = familyName;
        Variant = variant;
        IsSystemFont = isSystemFont;
    }

    public string FamilyName { get; } = string.Empty;
    public SubtitleFontVariant? Variant { get; }
    public bool IsSystemFont { get; }
    public string DisplayName => Variant is { Name.Length: > 0 } variant ? $"{FamilyName} {variant.Name}" : FamilyName;
}
