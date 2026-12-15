namespace AegiNext.Application.Presets;

/// <summary>The effect library has completed a commit or successfully loaded snapshots of different revisions.</summary>
public sealed class EffectLibraryChangedEventArgs(EffectLibrarySnapshot previous, EffectLibrarySnapshot current) : EventArgs
{
    public EffectLibrarySnapshot Previous { get; } = previous;
    public EffectLibrarySnapshot Current { get; } = current;
}
