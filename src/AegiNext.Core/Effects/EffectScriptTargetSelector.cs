namespace AegiNext.Core.Effects;

/// <summary>Templates that do not carry the project's identity; fixed ranges use a base grapheme as the starting point and a specified number of graphemes.</summary>
public sealed record EffectScriptTargetSelector(EffectScriptTargetKind Kind, int Start = 1, int Count = 1);
