namespace AegiNext.Core.Effects;

/// <summary>No-side-effect expression node type.</summary>
public enum EffectScriptExpressionKind
{
    LITERAL,
    NAME,
    UNARY,
    BINARY,
    CALL
}
