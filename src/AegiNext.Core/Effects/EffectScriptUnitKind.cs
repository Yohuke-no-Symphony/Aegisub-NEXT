namespace AegiNext.Core.Effects;

/// <summary>The script supports a limited set of text grouping methods; it does not utilize regular expressions or natural language tokenization techniques.</summary>
public enum EffectScriptUnitKind
{
    GROUP,
    GRAPHEME,
    CHUNK,
    WORD,
    LINE,
    PARAGRAPH,
    SPLIT,
    KARAOKE
}
