using System.Globalization;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.EffectDesigner;

namespace AegiNext.Desktop.Tests;

public sealed class InspectorValueTests
{
    [Fact]
    public void ParameterChoicesFollowCurrentDefaultsEvenWithAnUnfinishedDeclaration()
    {
        var work = new EffectDesignDocument
        {
            Nodes =
            [
                BlockPalette.Line("var scale = vec2(0.2, 0.2) label \"Scale\" suggest [\"Half\": vec2(0.5, 0.5)]"),
                BlockPalette.Line("var incomplete = vec2("),
                BlockPalette.Line("var duration = 250ms # default"),
                BlockPalette.Line("var Scale = 1 / 4")
            ]
        };

        var parameters = InspectorValue.Parameters(work);

        Assert.Equal(3, parameters.Count);
        Assert.Equal(EffectScriptParameterValue.Parse("vec2(0.2, 0.2)"), parameters["scale"]);
        Assert.Equal(EffectScriptParameterValue.Parse("250ms"), parameters["duration"]);
        Assert.Equal(EffectScriptParameterValue.FromNumber(0.25m), parameters["Scale"]);
    }

    [Theory]
    [InlineData("at 1 scale factor(scale)", 1, EffectScriptParameterKind.VECTOR2, true)]
    [InlineData("at 1 scale factor(0.2, 0.4)", 2, EffectScriptParameterKind.NUMBER, true)]
    [InlineData("at 1 mask-scale vec2(0.5, 1)", 1, EffectScriptParameterKind.VECTOR2, true)]
    [InlineData("at 1 scale offset(0.2, 0.4)", 1, EffectScriptParameterKind.NUMBER, false)]
    [InlineData("at 1 position offset(distance)", 1, EffectScriptParameterKind.VECTOR2, false)]
    [InlineData("at 0.5 position base", 0, EffectScriptParameterKind.NUMBER, true)]
    [InlineData("at 1 opacity 0.5 power(2)", 1, EffectScriptParameterKind.NUMBER, true)]
    [InlineData("at 1 opacity 0.5 power(2)", 2, EffectScriptParameterKind.NUMBER, false)]
    [InlineData("at 1 fill rgba(1, 0, 0, 1)", 1, EffectScriptParameterKind.COLOR, false)]
    [InlineData("at 1 rotation (1, 2, 3)", 1, EffectScriptParameterKind.VECTOR3, false)]
    [InlineData("at 1 rotation 45", 1, EffectScriptParameterKind.NUMBER, false)]
    [InlineData("segment exit fixed duration repeat 3", 0, EffectScriptParameterKind.DURATION, false)]
    [InlineData("segment stay flex 1 cycle 300ms", 1, EffectScriptParameterKind.DURATION, false)]
    [InlineData("stagger 60ms", 0, EffectScriptParameterKind.DURATION, false)]
    [InlineData("if clip.hasKaraoke", 0, EffectScriptParameterKind.BOOLEAN, false)]
    [InlineData("unit chunk( 2 )", 0, EffectScriptParameterKind.NUMBER, false)]
    [InlineData("unit split(\"/\", \"#\")", 1, EffectScriptParameterKind.STRING, false)]
    [InlineData("for i in range(1, 10, 2)", 2, EffectScriptParameterKind.NUMBER, false)]
    [InlineData("var scale = vec2(1, 1)", 0, null, false)]
    public void ParameterKindAndUnitsFollowTheSlot(string line, int index, EffectScriptParameterKind? kind, bool percentage)
    {
        var node = BlockPalette.Line(line);
        var slots = EffectDesignScript.GetExpressions(line);

        Assert.Equal(kind, InspectorValue.ExpectedKind(node, slots, index));
        Assert.Equal(percentage, InspectorValue.IsPercentage(node, slots[index]));
    }

    [Theory]
    [InlineData("0.2", "20")]
    [InlineData("1.125", "112,5")]
    [InlineData("-0.000125", "-0,0125")]
    [InlineData("0.1234567890123456789012345678", "12,34567890123456789012345678")]
    public void PercentagesRoundTripFromLocalizedInputToExactDsl(string literal, string expected)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.True(InspectorValue.TryFormatPercent(literal, out var display));
            Assert.Equal(expected, display);
            Assert.True(InspectorValue.TryParsePercent(display, out var source));
            Assert.Equal(literal, source);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("scale")]
    [InlineData("1 / 4")]
    [InlineData("250ms")]
    [InlineData("vec2(1, 1)")]
    [InlineData("0.12345678901234567890123456789")]
    [InlineData("1e-29")]
    public void ExpressionsAndLossyDecimalsRemainInSourceForm(string text)
    {
        Assert.False(InspectorValue.TryFormatPercent(text, out _));
        Assert.False(InspectorValue.TryParsePercent(text, out _));
    }

    [Fact]
    public void ConversionRejectsValuesOutsideTheExactPercentageRange()
    {
        Assert.False(InspectorValue.TryFormatPercent(decimal.MaxValue.ToString(CultureInfo.InvariantCulture), out _));
        Assert.False(InspectorValue.TryParsePercent("1e-28", out _));
    }
}
