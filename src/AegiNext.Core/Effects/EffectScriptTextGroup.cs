using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>The script group is located within the continuous UTF-16 range in the original subtitle text; the parsing result always occurs at the boundaries of complete grapheme.</summary>
public sealed record EffectScriptTextGroup(int Utf16Start, int Utf16Length)
{
    public MediaTimeRange? Timing { get; init; }
}
