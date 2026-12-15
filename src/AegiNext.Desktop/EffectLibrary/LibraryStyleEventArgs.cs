using AegiNext.Core.Presets;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>A preset of independent subtitle styles that can be saved, applied, or overwritten.</summary>
public sealed class LibraryStyleEventArgs(SubtitleStylePreset preset) : EventArgs
{
    public SubtitleStylePreset Preset { get; } = preset;
}
