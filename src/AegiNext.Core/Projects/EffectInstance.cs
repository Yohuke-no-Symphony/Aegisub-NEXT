using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Projects;

/// <summary>An example of an effect with adjustable parameters attached to a clip; the content of the clip is used during specific periods, and the script is saved as a standalone source code snapshot.</summary>
public sealed record EffectInstance
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "Effect";
    public string Source { get; init; } = string.Empty;
    public ImmutableDictionary<string, EffectScriptParameterValue> Parameters { get; init; } =
        ImmutableDictionary<string, EffectScriptParameterValue>.Empty;
    public MediaTime Start { get; init; }
    public MediaTime End { get; init; } = new(10);
    public bool IsEnabled { get; init; } = true;
    public AnimationTrackTarget? TargetContext { get; init; }
}
