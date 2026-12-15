namespace AegiNext.Core.Effects;

internal sealed class EffectScriptExpansionBudget(CancellationToken cancellationToken)
{
    private int count;

    internal void Step(EffectScriptStatement statement)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (++count > 100000)
        {
            throw new EffectScriptException("Execution exceeds the cumulative budget of 100,000 statements for a single target.", statement.Line, statement.Column);
        }
    }
}
