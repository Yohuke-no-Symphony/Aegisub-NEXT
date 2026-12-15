namespace AegiNext.Core.Effects;

/// <summary>The type of persistent values for template parameters.</summary>
public enum EffectScriptParameterKind
{
    NUMBER,
    DURATION,
    BOOLEAN,
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "The parameter type name matches its DSL and persistence token.")]
    STRING,
    VECTOR2,
    VECTOR3,
    COLOR
}
