namespace AegiNext.Core.Effects;

/// <summary>An insertion, its UTF-16 replacement range, and its contextual explanation.</summary>
public sealed record EffectScriptCompletionCandidate(int Start, int Length, string Insertion, string Label, EffectScriptCompletionHint Hint);
