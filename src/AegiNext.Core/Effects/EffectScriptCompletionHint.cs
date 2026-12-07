using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Core.Effects;

/// <summary>Identifies the explanation shown next to a completion candidate.</summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Enum members use ALL_UPPER.")]
public enum EffectScriptCompletionHint
{
    ABSOLUTE,
    AT,
    BASE,
    COLOR,
    COMPRESS,
    CONTEXT,
    CYCLE,
    DELAY,
    END,
    ENDPOINTS,
    FACTOR,
    FIXED,
    FLEX,
    FOR,
    HEADER,
    IF,
    INTERPOLATION,
    OFFSET,
    OPTIONS,
    ORDER,
    PARAMETER,
    PATH,
    PING_PONG,
    REJECT,
    REPEAT,
    SCALAR,
    SCOPE,
    SCOPE_END,
    STAGGER,
    STATE,
    SUGGEST,
    TARGET,
    UNIT,
    VECTOR,
}
