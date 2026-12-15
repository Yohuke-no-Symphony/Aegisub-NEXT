using System.Collections.Immutable;
using AegiNext.Core.Presets;

namespace AegiNext.Core.Fonts;

/// <summary>Carry a font family in the original font file; the collection file remains intact, without trimming according to instances or glyphs.</summary>
public sealed record FontFamilyBundle(string FamilyName, ImmutableArray<EmbeddedSubtitleFont> Files);
