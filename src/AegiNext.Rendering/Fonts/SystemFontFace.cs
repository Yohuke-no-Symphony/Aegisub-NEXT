using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Rendering.Fonts;

/// <summary>The immutable candidates in the system font directory and their native font positioning information.</summary>
public sealed record SystemFontFace
{
    public string FamilyName { get; init; } = string.Empty;
    public ImmutableArray<string> Aliases { get; init; } = [];
    public SubtitleFontVariant Variant { get; init; } = new();
    public bool IsVariable { get; init; }
    public string SourceFamilyName { get; init; } = string.Empty;
    public int StyleIndex { get; init; }
    public int NamedInstanceIndex { get; init; }
    public int CollectionIndex { get; init; }
    public bool IsStyleEnumerated { get; init; }
    /// <summary>This candidate is provided in the original file of the application's font library. It does not depend on any operating system installations.</summary>
    public bool IsApplicationFont => ApplicationSource is not null;
    internal ApplicationFontFaceSource? ApplicationSource { get; init; }
    public string DisplayName => string.IsNullOrWhiteSpace(Variant.Name) ? FamilyName : $"{FamilyName} {Variant.Name}";
}
