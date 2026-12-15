using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

/// <summary>Retains the template declaration of the source position and expression; the control flow is only executed during instance compilation.</summary>
public sealed record EffectScriptStatement(EffectScriptStatementKind Kind, string Name, string Text,
    ImmutableArray<EffectScriptExpression> Expressions, ImmutableArray<EffectScriptStatement> Statements,
    int Line, int Column)
{
    public ImmutableArray<EffectScriptStatement> Alternatives { get; init; } = [];
    public bool HasCycle { get; init; }
    public bool HasRepeat { get; init; }
    public bool PingPong { get; init; }
    public EffectScriptValueKind ValueKind { get; init; }

    internal bool IsKaraokeUnit => Kind == EffectScriptStatementKind.FIELD && Name == "unit" && Expressions[0].Literal?.Text == "karaoke";

    internal bool ReadsKaraokeState => Expressions.Any(expression => expression.ReadsKaraokeState) ||
        Statements.Any(child => child.ReadsKaraokeState) || Alternatives.Any(child => child.ReadsKaraokeState);
}
