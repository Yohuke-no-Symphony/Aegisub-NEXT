using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;

namespace AegiNext.Application.Presets;

/// <summary>Current .aegistyles ZIP swap files explicitly indicate whether they contain the entire font family.</summary>
public sealed record SubtitleStylePackage
{
    public SubtitleStylePresetCollection Styles { get; init; } = new();
    public bool IncludesFonts { get; init; } = true;
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
}
