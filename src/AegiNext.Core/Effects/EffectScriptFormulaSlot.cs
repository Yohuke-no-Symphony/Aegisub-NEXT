namespace AegiNext.Core.Effects;

/// <summary>A replaceable expression in one directive, with a zero-based UTF-16 offset.</summary>
public readonly record struct EffectScriptFormulaSlot(string Role, int Start, string Text)
{
    public int Length => Text.Length;

    public string Replace(string line, string formula)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(formula);
        if (Start < 0 || Start > line.Length - Length || !line.AsSpan(Start, Length).SequenceEqual(Text))
        {
            throw new InvalidOperationException("The expression has changed.");
        }
        return string.Concat(line.AsSpan(0, Start), formula, line.AsSpan(Start + Length));
    }
}
