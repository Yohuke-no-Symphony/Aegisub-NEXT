using System.Collections.Immutable;
using AegiNext.Application.Presets;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>The saved snapshots of the script selected on the left side, including built-in templates.</summary>
public sealed class LibraryEffectsExportEventArgs(ImmutableArray<EffectScriptPreset> presets) : EventArgs
{
    public ImmutableArray<EffectScriptPreset> Presets { get; } = presets;
}
