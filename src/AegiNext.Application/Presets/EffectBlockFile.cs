using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Presets;

internal sealed record EffectBlockFile(string Format, int Version, EffectBlock Block);
