using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

/// <summary>Declarative effect scripts; only describe keyframes of time periods and attributes, without executing any general code.</summary>
public sealed record EffectScript(string Id, EffectScriptShortClipPolicy ShortClipPolicy,
    ImmutableArray<EffectScriptSegment> Segments)
{
    public ImmutableArray<EffectScriptParameter> Parameters { get; init; } = [];
    public ImmutableArray<EffectScriptStatement> Statements { get; init; } = [];
    public int Version { get; init; } = 1;
    public ImmutableArray<EffectScriptScope> Scopes { get; init; } = [];

    /// <summary>Checks all branches for karaoke grouping before a preview subtitle exists.</summary>
    public bool UsesKaraokeUnit(IReadOnlyDictionary<string, EffectScriptParameterValue> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return Statements.Any(UsesUnit);

        bool UsesUnit(EffectScriptStatement statement)
        {
            if (statement.Kind != EffectScriptStatementKind.SCOPE)
            {
                return statement.Statements.Any(UsesUnit) || statement.Alternatives.Any(UsesUnit);
            }
            var unit = statement.Statements.FirstOrDefault(field => field is { Kind: EffectScriptStatementKind.FIELD, Name: "unit" });
            if (unit?.Expressions[0] is not { Kind: EffectScriptExpressionKind.NAME } name)
            {
                return unit?.IsKaraokeUnit == true;
            }
            var value = parameters.TryGetValue(name.Text, out var supplied)
                ? supplied : Parameters.FirstOrDefault(parameter => parameter.Name == name.Text)?.DefaultValue;
            return value?.Text == "karaoke";
        }
    }
}
