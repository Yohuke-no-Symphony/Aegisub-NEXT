using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

/// <summary>Compile the evaluation expression and its exact source position.</summary>
public sealed record EffectScriptExpression(EffectScriptExpressionKind Kind, string Text,
    ImmutableArray<EffectScriptExpression> Arguments, int Line, int Column)
{
    internal EffectScriptRational? ExactNumber { get; init; }
    public EffectScriptParameterValue? Literal { get; init; }

    internal bool ReadsKaraokeState => Kind == EffectScriptExpressionKind.NAME && Text == "clip.hasKaraoke" ||
        Arguments.Any(argument => argument.ReadsKaraokeState);
}
