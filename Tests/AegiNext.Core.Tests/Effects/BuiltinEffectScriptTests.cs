using AegiNext.Core.Editing;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Tests.Effects;

public sealed class BuiltinEffectScriptTests
{
    [Fact]
    public void SmartEntranceUsesTheInstanceWindowAndCompressesItsShortFade()
    {
        var line = new SubtitleLine { Text = "雨" };
        var shortFade = Assert.Single(Compile("smart-in", line, new(1, 10)).Channels);
        Assert.Equal(AnimationProperty.OPACITY, shortFade.Target.Property);
        Assert.Equal(new MediaTime(1, 10), shortFade.End);
        var spring = Compile("smart-in", line, new(3, 5));
        Assert.Contains(spring.Channels, channel => channel.Target.Property == AnimationProperty.SCALE);
        Assert.Contains(spring.Channels, channel => channel.Target.Property == AnimationProperty.POSITION);
    }

    [Theory]
    [InlineData("left", -16, 0)]
    [InlineData("right", 16, 0)]
    [InlineData("up", 0, -16)]
    [InlineData("down", 0, 16)]
    public void PanDirectionSelectsOneAxisOnAGraphicClip(string direction, int x, int y)
    {
        var template = BuiltinEffectScripts.Get("pan-zoom");
        var layer = new ProjectLayer { Kind = LayerKind.SHAPE, Shape = new(ShapeKind.RECTANGLE, 100, 60) };
        var instance = new EffectInstance { Source = template.Source, End = layer.End };
        instance = instance with { Parameters = instance.Parameters.Add("direction", EffectScriptParameterValue.FromString(direction)) };
        var plan = EffectScriptCompiler.CompileInstance(template.Script, instance, layer, null);
        var position = Assert.Single(plan.Channels, channel => channel.Target.Property == AnimationProperty.POSITION);
        Assert.Equal(new ScenePoint(x, y), SceneEvaluator.EvaluateVectorTrack(position.Offset, instance.End));
        Assert.Contains(plan.Channels, channel => channel.Target.Property == AnimationProperty.SCALE);
    }

    [Fact]
    public void WeaveAlternatesCompleteGraphemes()
    {
        var line = new SubtitleLine { Text = "月👩‍💻e\u0301" };
        var weave = Compile("letter-weave", line);
        Assert.Equal([1, 5, 2], weave.Ranges.Select(range => range.Utf16Length));
        var positions = weave.Channels.Where(channel => channel.Target.Property == AnimationProperty.POSITION);
        Assert.Equal([-18d, 18d, -18d], positions.Select(channel =>
            SceneEvaluator.EvaluateVectorTrack(channel.Offset, channel.Start + (channel.End - channel.Start) * 2 / 5).Y));
    }

    [Fact]
    public void WordAccentDefaultsToTheLastWordAndMatchesOnlyWholeWords()
    {
        var words = new SubtitleLine { Text = "星 星光 星 夜" };
        Assert.Equal(7, Assert.Single(Compile("word-accent", words).Ranges).Utf16Start);
        var matches = Compile("word-accent", words, keyword: "星");
        Assert.Equal([0, 5], matches.Ranges.Select(range => range.Utf16Start));
        Assert.Empty(Compile("word-accent", words, keyword: "月").Channels);
    }

    [Theory]
    [InlineData("karaoke-lift", AnimationProperty.POSITION, 5)]
    [InlineData("karaoke-pulse", AnimationProperty.SCALE, 5)]
    [InlineData("karaoke-sway", AnimationProperty.ROTATION, 5)]
    [InlineData("karaoke-glow", AnimationProperty.STROKE_BLUR, 5)]
    [InlineData("karaoke-rhythm", AnimationProperty.SCALE, 1)]
    public void KaraokeVariantsPreserveWholeNotesGapsAndUntimedText(string id, AnimationProperty property, int fallbackGroups)
    {
        var line = new SubtitleLine
        {
            Text = "夜空中的星",
            Karaoke =
            [
                new(0, 2, new(0), new(1, 2), SceneColor.White),
                new(2, 1, new(3, 5), new(4, 5), SceneColor.White),
                new(4, 1, new(1), new(1001, 1000), SceneColor.White)
            ]
        };
        var plan = Compile(id, line);
        Assert.Contains(plan.Channels, channel => channel.Target.Property == property);
        Assert.Equal(line.Karaoke.Select(note => (note.Utf16Start, note.Utf16Length)),
            plan.Ranges.Select(range => (range.Utf16Start, range.Utf16Length)));
        for (var index = 0; index < plan.Ranges.Length; index++)
        {
            var note = line.Karaoke[index];
            var channels = plan.Channels.Where(channel => channel.Target.TextRangeId == plan.Ranges[index].Id).ToArray();
            Assert.NotEmpty(channels);
            Assert.All(channels, channel => Assert.Equal((note.Start, note.End), (channel.Start, channel.End)));
        }

        var fallback = Compile(id, line with { InactiveKaraoke = line.Karaoke, Karaoke = [] });
        Assert.Equal(fallbackGroups, fallback.Ranges.Length);
        Assert.NotEmpty(fallback.Channels);
        Assert.All(fallback.Channels, channel => Assert.Equal(SubtitleAnimationState.NORMAL, channel.Target.State));
    }

    [Theory]
    [InlineData(500, true, true)]
    [InlineData(499, true, false)]
    [InlineData(200, true, false)]
    [InlineData(199, false, true)]
    public void RhythmChoosesSustainBounceOrPulseAtTheDurationThresholds(int milliseconds, bool moves, bool scales)
    {
        var line = new SubtitleLine
        {
            Text = "夜空",
            Karaoke = [new(0, 2, new(0), new(milliseconds, 1000), SceneColor.White)]
        };
        var channels = Compile("karaoke-rhythm", line).Channels;
        Assert.Equal(moves, channels.Any(channel => channel.Target.Property == AnimationProperty.POSITION));
        Assert.Equal(scales, channels.Any(channel => channel.Target.Property == AnimationProperty.SCALE));
    }

    private static CompiledEffectScript Compile(string id, SubtitleLine line, MediaTime? duration = null, string? keyword = null)
    {
        var template = BuiltinEffectScripts.Get(id);
        var layer = new ProjectLayer { SubtitleId = line.Id, End = line.End };
        var instance = new EffectInstance { Source = template.Source, End = duration ?? line.End };
        if (keyword is not null)
        {
            instance = instance with { Parameters = instance.Parameters.Add("keyword", EffectScriptParameterValue.FromString(keyword)) };
        }
        return EffectScriptCompiler.CompileInstance(template.Script, instance, layer, line);
    }
}
