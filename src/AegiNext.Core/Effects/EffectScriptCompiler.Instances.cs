using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

public static partial class EffectScriptCompiler
{
    /// <summary>Compile a instance as a temporary range and retain the affine channels that maintain upstream semantics; do not modify the manual tracks or projects.</summary>
    public static CompiledEffectScript CompileInstance(EffectScript script, EffectInstance instance, ProjectLayer layer,
        SubtitleLine? subtitle, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(layer);
        try
        {
            return EffectScriptInstanceCompiler.Compile(script, instance, layer, subtitle, cancellationToken);
        }
        catch (Exception error) when (error is OverflowException or DivideByZeroException or InvalidOperationException or InvalidDataException)
        {
            throw new EffectScriptException("Exact instance evaluation exceeds the representation range: " + error.Message, innerException: error);
        }
    }

    private static EffectScript LegacyProjection(EffectScript script, bool tracksOnly)
    {
        if (script.Version != 3)
        {
            return script;
        }
        if (tracksOnly && script.Scopes is [{ Target.Kind: EffectScriptTargetKind.CURRENT, Unit.Kind: EffectScriptUnitKind.GROUP, State: SubtitleAnimationState.NORMAL } scope])
        {
            return new(script.Id, script.ShortClipPolicy, scope.Segments);
        }
        return script with { Version = 2, Parameters = [], Statements = [] };
    }

    internal static AnimationTrackTarget ResolveInstanceTarget(EffectScriptKeyframe frame, ProjectLayer layer,
        AnimationTrackTarget context, SubtitleLine? subtitle) => ResolveTarget(frame, layer, context, subtitle);
}
