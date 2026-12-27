using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.EffectDesigner;

namespace AegiNext.Desktop.Tests;

public sealed class BlockFieldsTests
{
    [Fact]
    public void BuiltinLinesCanOpenAndCommitEveryFieldWithoutReformattingOrChangingTheSource()
    {
        foreach (var template in BuiltinEffectScripts.Templates)
        {
            var shadowed = template.Script.Parameters.Any(parameter => parameter.Name == "karaoke");
            foreach (var line in EffectDesignScript.Import(template.Source).Walk())
            {
                var fields = BlockFields.Read(line, shadowed);
                Assert.NotEmpty(fields);
                Assert.Distinct(fields.Select(field => field.Key));
                foreach (var field in fields)
                {
                    Assert.False(string.IsNullOrWhiteSpace(field.Label));
                    Assert.False(string.IsNullOrWhiteSpace(field.Display(field.Value)));
                    Assert.Equal(line.Text, field.Replace(field.Value));
                    if (field.Options.Length != 0)
                    {
                        Assert.Contains(field.Value, field.Options);
                    }
                }
            }
        }
    }

    [Fact]
    public void SegmentFieldsSwitchModesAndKeepCycleWhenRequiredByPingPong()
    {
        const string SEGMENT = "segment motion fixed (clip.duration / 2) repeat 3 pingpong";
        Assert.Equal(["name", "time", "duration", "repeat", "pingpong"], Fields(SEGMENT).Select(f => f.Key));
        Assert.Equal("segment motion fixed (clip.duration / 2) pingpong", Change(SEGMENT, "repeat", ""));
        Assert.Equal("segment motion fixed 2s repeat 3 pingpong", Change(SEGMENT, "duration", "2s"));
        var flex = Change(SEGMENT, "time", "flex");
        Assert.Equal("segment motion flex 1 cycle 300ms pingpong", flex);
        Assert.Equal(["name", "time", "weight", "cycle", "pingpong"], Fields(flex).Select(f => f.Key));
        Assert.Equal("segment motion flex 1 cycle 300ms", Change(flex, "pingpong", "once"));
        Assert.Equal("segment motion flex 1", Change(flex, "cycle", ""));
        Assert.Equal(flex, Change("segment motion flex 1", "pingpong", "pingpong"));
        Assert.Equal("segment motion fixed 300ms pingpong", Change(flex, "time", "fixed"));
    }

    [Fact]
    public void KeyframeChipsRespectPropertyConstraintsAndSeparateCoordinatesFromCurve()
    {
        const string AT = "at i / (count - 1) position offset((width / 2), -20) power(2 + 1)";
        Assert.Equal(["progress", "property", "mode", "x", "y", "curve", "exponent"], Fields(AT).Select(f => f.Key));
        Assert.Equal("at i / (count - 1) position offset((width / 2), -height) power(2 + 1)", Change(AT, "y", "-height"));
        Assert.Equal("at i / (count - 1) position offset((width / 2), -20) ease-in", Change(AT, "curve", "ease-in"));
        var path = Change(AT, "property", "path-progress");
        Assert.Equal("at i / (count - 1) path-progress 0 power(2 + 1)", path);
        Assert.Equal(["absolute"], Fields(path).Single(f => f.Key == "mode").Options);
        Assert.Equal(["base", "absolute"], Fields("at 1 fill base").Single(f => f.Key == "mode").Options);
        Assert.Equal("at 0 scale factor(1, 1)", Change("at 0 scale base", "mode", "factor"));
        Assert.Equal("at 1 scale vec2(1, (3 + 2))", Change("at 1 scale vec2(1, 2)", "y", "(3 + 2)"));
        Assert.Equal("at 0 fill rgba(0, 0, 1, mix)", Change("at 0 fill rgba(0, 0, 1, 1)", "a", "mix"));
        Assert.Equal("at 0 rotation (1, 2, spin)", Change("at 0 rotation (1, 2, 3)", "z", "spin"));
        Assert.Contains(Fields("at 0 scale vec2(1, 2) + vec2(3, 4)"), field => field.Key == "value");
    }

    [Theory]
    [InlineData("effect \"example\" version 3", "name", "new-id", "effect \"new-id\" version 3")]
    [InlineData("short-clip reject", "policy", "compress", "short-clip compress")]
    [InlineData("scope letters current", "target", "range", "scope letters range(1, 1)")]
    [InlineData("scope letters range(1, 1)", "count", "i + 3", "scope letters range(1, i + 3)")]
    [InlineData("unit chunk(2)", "count", "5", "unit chunk(5)")]
    [InlineData("unit split(\"#\", \"a,b\")", "unit2", "\"|\"", "unit split(\"#\", \"|\")")]
    [InlineData("order reverse", "order", "forward", "order forward")]
    [InlineData("state active", "state", "normal", "state normal")]
    [InlineData("state display", "formula", "style", "state style")]
    [InlineData("delay 0ms", "delay", "1s", "delay 1s")]
    [InlineData("stagger 60ms", "stagger", "speed", "stagger speed")]
    [InlineData("if true", "condition", "clip.hasKaraoke", "if clip.hasKaraoke")]
    [InlineData("elif false", "condition", "not reverse", "elif not reverse")]
    [InlineData("for i in range(0, 2)", "step", "3", "for i in range(0, 2, 3)")]
    [InlineData("for i in range(0, 2, 3)", "step", "", "for i in range(0, 2)")]
    [InlineData("var x = 2 label \"X\"", "type", "duration", "var x = 100ms label \"X\"")]
    [InlineData("var x = 2 options [\"A\": 2, \"B\": 3]", "option2", "4", "var x = 2 options [\"A\": 2, \"B\": 4]")]
    [InlineData("var x = 2 suggest [\"A, B\": 2]", "suggest1", "4", "var x = 2 suggest [\"A, B\": 4]")]
    [InlineData("at 0 mask-node(1, 3).position offset(0, 0) # note", "x", "7", "at 0 mask-node(1, 3).position offset(7, 0) # note")]
    public void ChangingOneFieldPreservesSiblingExpressions(string source, string field, string value, string expected)
    {
        Assert.Equal(expected, Change(source, field, value));
    }

    [Fact]
    public void KaraokeIsAFormulaWhenShadowedAndAnExplicitLiteralAfterSelection()
    {
        var unit = BlockPalette.Line("unit karaoke");
        var literal = Assert.Single(BlockFields.Read(unit));
        Assert.Equal("karaoke", literal.Value);
        var shadowed = BlockFields.Read(unit, true);
        Assert.Equal(["unit", "formula"], shadowed.Select(f => f.Key));
        Assert.Equal("unit \"karaoke\"", shadowed[0].Replace("karaoke"));
        Assert.Equal("unit other", shadowed[1].Replace("other"));
        Assert.Empty(BlockFields.Read(new() { Kind = "group", Text = "unit karaoke" }));
    }

    [Fact]
    public void UnfinishedInputNeverRequiresACompleteScriptToShowFields()
    {
        foreach (var template in BuiltinEffectScripts.Templates)
        {
            foreach (var node in EffectDesignScript.Import(template.Source).Walk())
            {
                for (var n = 0; n < node.Text.Length; n++)
                {
                    foreach (var field in BlockFields.Read(node with { Text = node.Text[..n] }))
                    {
                        _ = field.Display(field.Value);
                        _ = field.Replace(field.Value);
                    }
                }
            }
        }
    }

    private static BlockField[] Fields(string line) => BlockFields.Read(BlockPalette.Line(line));
    private static string Change(string line, string key, string value) => Fields(line).Single(f => f.Key == key).Replace(value);
}
