namespace AegiNext.Rendering.Tests;

/// <summary>Use macOS to provide Chinese text and emojis provided by the system, thereby verifying the authenticity of the system rollback.</summary>
public sealed class MacSystemFontFactAttribute : FactAttribute
{
    /// <summary>Other platforms still retain the option to explicitly skip these situations. Missing system fonts are not considered valid entries.</summary>
    public MacSystemFontFactAttribute()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Skip = "Requires macOS system CJK and emoji fonts.";
        }
    }
}
