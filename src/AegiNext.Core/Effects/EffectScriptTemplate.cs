namespace AegiNext.Core.Effects;

/// <summary>It allows for the preservation of both editable source text and validated script data.</summary>
public sealed record EffectScriptTemplate(string Source, EffectScript Script);
