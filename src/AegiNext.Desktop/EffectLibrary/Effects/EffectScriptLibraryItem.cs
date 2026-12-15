using AegiNext.Application.Presets;

namespace AegiNext.Desktop.EffectLibrary.Effects;

/// <summary>Built-in read-only scripts and personal templates are included in the setup list for unified projection.</summary>
public sealed record EffectScriptLibraryItem(EffectScriptPreset Preset, bool IsBuiltin)
{
    public Guid Id => Preset.Id;
    public string Name => Preset.Name;
}
