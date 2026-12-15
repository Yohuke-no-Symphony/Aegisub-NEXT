using AegiNext.Rendering.Fonts;

namespace AegiNext.Rendering.Tests;

/// <summary>The Siyuan blackbody radiator that needs to be installed in the actual environment is required for successful verification. The successful capture of other fonts does not replace the requirements of this item.</summary>
public sealed class MacSourceHanFontFactAttribute : FactAttribute
{
    /// <summary>It uses the font directory and all localized aliases to identify Siyuan Blackface. If necessary, it will simply skip over those cases where this functionality is not available.</summary>
    public MacSourceHanFontFactAttribute()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Skip = "Requires macOS and an installed Source Han Sans family.";
            return;
        }
        var catalog = new SystemFontCatalog();
        if (!catalog.InstalledFaces.Any(face => Matches(face.FamilyName) || face.Aliases.Any(Matches)))
        {
            Skip = "The actual system font catalog has no Source Han Sans, 思源黑 or 源ノ角 family or alias.";
        }
    }

    internal static bool Matches(string name)
    {
        return name.Contains("Source Han Sans", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("思源黑", StringComparison.Ordinal) || name.Contains("源ノ角", StringComparison.Ordinal);
    }
}
