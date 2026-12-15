using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>The script value consists of a single literal with dimensions; the base value refers directly to the underlying value used before the application begins.</summary>
public sealed record EffectScriptValue(EffectScriptValueKind Kind, AnimationValue? Literal = null)
{
    /// <summary>Construct existing script literals using scalar or two-dimensional vectors.</summary>
    public EffectScriptValue(EffectScriptValueKind kind, double x, double? y = null)
        : this(kind, y is { } second ? AnimationValue.FromVector(new(x, second)) : AnimationValue.FromScalar(x))
    {
    }

    public double X => Literal is { } literal ? literal.GetComponent(0) : 0;
    public double? Y => Literal is { IsVector: true } literal ? literal.Vector.Y : null;
}
