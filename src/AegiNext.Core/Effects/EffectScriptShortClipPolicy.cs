namespace AegiNext.Core.Effects;

/// <summary>When the clip is not enough to accommodate the fixed segment, the fixed segment will be compressed proportionally, or the application will be rejected.</summary>
public enum EffectScriptShortClipPolicy
{
    COMPRESS,
    REJECT
}
