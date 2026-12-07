namespace AegiNext.Core.Effects;

/// <summary>A syntax category and its range in UTF-16 code units.</summary>
public readonly record struct EffectScriptSyntaxToken(int Start, int Length, EffectScriptSyntaxKind Kind);
