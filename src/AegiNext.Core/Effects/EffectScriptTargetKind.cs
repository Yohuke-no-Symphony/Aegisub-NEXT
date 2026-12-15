namespace AegiNext.Core.Effects;

/// <summary>The script applies to the current panel target, the entire subtitle, or a fixed grapheme interval.</summary>
public enum EffectScriptTargetKind
{
    CURRENT,
    SUBTITLE,
    RANGE
}
