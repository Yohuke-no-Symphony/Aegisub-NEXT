using AegiNext.Application.Presets;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>Set the page to commit the verified script source and stabilize the personal identity to the host.</summary>
public sealed class LibraryEffectEventArgs(EffectScriptPreset preset) : EventArgs
{
    public EffectScriptPreset Preset { get; } = preset;
}
