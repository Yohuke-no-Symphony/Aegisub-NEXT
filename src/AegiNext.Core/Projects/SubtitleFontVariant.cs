using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The identities of system font naming variants, as well as their design characteristics, do not include any information related to platform fonts or font file paths.</summary>
public readonly record struct SubtitleFontVariant
{
    /// <summary>Created a variant with a font weight of 400 and standard width. Before saving, it is necessary to specify a unique name for the variant.</summary>
    public SubtitleFontVariant()
    {
    }

    public string Name { get; init; } = string.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostScriptName { get; init; }
    public int Weight { get; init; } = 400;
    public int Width { get; init; } = 5;
    public bool Italic { get; init; }
}
