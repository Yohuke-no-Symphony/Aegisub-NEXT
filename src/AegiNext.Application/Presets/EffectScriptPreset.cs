namespace AegiNext.Application.Presets;

/// <summary>A stable identity for the personal effect library, along with a display name and editable script sources.</summary>
public sealed record EffectScriptPreset(Guid Id, string Name, string Source);
