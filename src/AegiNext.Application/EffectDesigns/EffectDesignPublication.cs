using AegiNext.Application.Presets;

namespace AegiNext.Application.EffectDesigns;

internal sealed record EffectDesignPublication(int SchemaVersion, Guid WorkId, Guid Revision,
    EffectScriptPreset? Previous, EffectScriptPreset Target);
