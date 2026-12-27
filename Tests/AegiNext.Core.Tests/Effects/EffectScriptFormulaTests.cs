using AegiNext.Core.Effects;

namespace AegiNext.Core.Tests.Effects;

public sealed class EffectScriptFormulaTests
{
    [Theory]
    [InlineData("a - (b - c)")]
    [InlineData("a / (b * c)")]
    [InlineData("not (a == 0 or b == 1) and c")]
    [InlineData("angle * (1 - 2 * (group.index % 2))")]
    [InlineData("point / 3")]
    [InlineData("effect.duration <= 2 * duration")]
    [InlineData("vec3(-a, 5e-34, +(1 + b))")]
    [InlineData("rgba(color.r, color.g, color.b, color.a)")]
    [InlineData("\"abc#\" == group.text")]
    [InlineData("100ms + 0.10s")]
    public void FormattingPreservesOperandsOrderAndExactLiterals(string source)
    {
        var original = EffectScriptFormula.Parse(source);
        var formatted = EffectScriptFormula.Format(original);
        Assert.Equal(source, formatted);
        Assert.Equal(formatted, EffectScriptFormula.Format(EffectScriptFormula.Parse(formatted)));
    }

    [Fact]
    public void FormulaEditsCheckTheSuppliedSymbolsAndExpectedUnitWithoutRunningTheBranch()
    {
        var symbols = new Dictionary<string, EffectScriptParameterKind>
        {
            ["duration"] = EffectScriptParameterKind.DURATION,
            ["effect.duration"] = EffectScriptParameterKind.DURATION
        };
        EffectScriptFormula.Validate("effect.duration < 2 * duration", symbols, EffectScriptParameterKind.BOOLEAN);
        EffectScriptFormula.Validate("false and (1 / 0 > 0)", symbols, EffectScriptParameterKind.BOOLEAN);
        Assert.Throws<EffectScriptException>(() => EffectScriptFormula.Validate("duration + 1", symbols));
        Assert.Throws<EffectScriptException>(() => EffectScriptFormula.Validate("group.duration", symbols));
        Assert.Throws<EffectScriptException>(() => EffectScriptFormula.Validate("duration", symbols, EffectScriptParameterKind.BOOLEAN));
        Assert.Throws<EffectScriptException>(() => EffectScriptFormula.Parse("\"\\s\""));
        Assert.Throws<EffectScriptException>(() => EffectScriptFormula.Parse("duration <"));
    }

    [Fact]
    public void FlatArithmeticKeepsTheExistingDepthBudgetAfterFormatting()
    {
        var source = string.Join(" + ", Enumerable.Repeat("1", 64));
        var printed = EffectScriptFormula.Format(EffectScriptFormula.Parse(source));
        Assert.Equal(source, printed);
        Assert.Throws<EffectScriptException>(() => EffectScriptFormula.Parse(printed + " + 1"));
    }

    [Theory]
    [InlineData("if effect.duration < 2 * duration", "effect.duration < 2 * duration")]
    [InlineData("for point in range(0, maxCount, -1)", "0|maxCount|-1")]
    [InlineData("scope letters range(i + 1, 2)", "i + 1|2")]
    [InlineData("unit split(\"#\", \"x, y\") # ignore me", "\"#\"|\"x, y\"")]
    [InlineData("  segment pulse fixed 150ms repeat count + 1 pingpong ", "150ms|count + 1")]
    [InlineData("segment pulse flex 1 cycle 300ms pingpong", "1|300ms")]
    [InlineData("var height = 12 label \"A # name\" suggest [\"a,b\":12,\"c:d\":14]", "12|\"A # name\"|12|14")]
    [InlineData("at 0.5 position offset(0, -height) power(1 + strength)", "0.5|0|-height|1 + strength")]
    [InlineData("at point / 3 rotation offset(angle * (1 - 2 * (group.index % 2))) ease-in-out", "point / 3|angle * (1 - 2 * (group.index % 2))")]
    [InlineData("at 1 scale base", "1")]
    [InlineData("at 0 mask-node(1, 2).position (3, 4)", "0|(3, 4)")]
    public void SlotsAreReplaceableWithoutLosingOtherDirectiveFields(string line, string expected)
    {
        var slots = EffectScriptFormula.GetSlots(line);
        Assert.Equal(expected, string.Join('|', slots.Select(slot => slot.Text)));
        var last = 0;
        foreach (var slot in slots)
        {
            Assert.True(slot.Start >= last);
            Assert.Equal(line, slot.Replace(line, slot.Text));
            last = slot.Start + slot.Length;
        }
    }
}
