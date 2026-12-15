using AegiNext.Core.Editing;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Tests.Effects;

public sealed class EffectScriptKaraokeTests
{
    private const string GROUPED = """
        effect "lyrics" version 3
        short-clip compress
        scope lyrics current
            unit karaoke
            segment move flex 1
                at 0 rotation base
                at 1 rotation offset(90)
            end
        end
        """;

    [Fact]
    public void TextSelectionIncludesOnlyWholeEnabledGroupsInOriginalTextOrder()
    {
        var line = new SubtitleLine
        {
            Text = "夜空 👩‍💻e\u0301星光",
            Karaoke = [Group(0, 2, 0, 400), Group(2, 1, 400, 500), Group(3, 5, 800, 900),
                Group(8, 2, 500, 800), Group(10, 2, 900, 1000)],
            AnimationRanges = [new(Guid.NewGuid(), 1, 10)]
        };
        var scope = Assert.Single(EffectScriptParser.Parse(GROUPED).Scopes);
        var context = new AnimationTrackTarget(AnimationProperty.FILL, TextRangeId: line.AnimationRanges[0].Id);
        var groups = EffectScriptGroupResolver.Resolve(scope, line, context);
        Assert.Equal(["👩‍💻", "e\u0301"], groups.Select(group => line.Text.Substring(group.Utf16Start, group.Utf16Length)));
        Assert.Equal(new MediaTimeRange(new(4, 5), new(9, 10)), groups[0].Timing);
        Assert.Equal(new MediaTimeRange(new(1, 2), new(4, 5)), groups[1].Timing);
        var reversed = scope with { Target = new(EffectScriptTargetKind.RANGE, 2, 5), Order = EffectScriptOrder.REVERSE };
        Assert.Equal(groups.Reverse(), EffectScriptGroupResolver.Resolve(reversed, line));
        Assert.Empty(EffectScriptGroupResolver.Resolve(scope, line with { InactiveKaraoke = line.Karaoke, Karaoke = [] }));
        Assert.Throws<EffectScriptException>(() => EffectScriptGroupResolver.Resolve(scope, line with { Karaoke = [Group(3, 2, 0, 10)] }));
    }

    [Theory]
    [InlineData("if group.start < 1s\nend")]
    [InlineData("scope word subtitle\nunit word\nif group.end > 0s\nend\nend")]
    [InlineData("scope song subtitle\nunit karaoke\ndelay group.duration\nend")]
    [InlineData("scope song subtitle\nunit karaoke\nif group.duration > 1\nend\nend")]
    [InlineData("scope song subtitle\nunit karaoke\nif group.text == 1\nend\nend")]
    [InlineData("scope song subtitle\nunit karaoke(2)\nend")]
    [InlineData("scope song subtitle\nunit mode\nif group.duration > 0s\nend\nend")]
    [InlineData("scope song subtitle\nunit karaoke\nif group.duration > 0s\ndelay 50ms\nend\nend")]
    [InlineData("scope song subtitle\nif clip.hasKaraoke\nunit karaoke\nend\nend")]
    public void InactiveBranchesStillCheckTheContextAndUnits(string body)
    {
        var error = Assert.Throws<EffectScriptException>(() => EffectScriptParser.Parse(
            $"effect \"invalid\" version 3\nshort-clip compress\nvar mode = \"karaoke\"\nif false\n{body}\nend"));
        Assert.True(error.Line >= 5);
    }

    [Fact]
    public void GroupTextIsTheSelectedOriginalTextForBothOrdinaryAndTimedGroups()
    {
        const string SOURCE = """
            effect "match" version 3
            short-clip compress
            scope lyrics current
                unit karaoke
                if group.text == "星光"
                    segment selected flex 1
                        at 0 rotation base
                        at 1 rotation offset(90)
                    end
                end
            end
            """;
        var line = new SubtitleLine { Text = "夜空 星光", Karaoke = [Group(0, 2, 0, 500), Group(3, 2, 500, 1000)] };
        foreach (var script in new[]
        {
            SOURCE,
            SOURCE.Replace("unit karaoke", "unit word", StringComparison.Ordinal),
            SOURCE.Replace("current", "range(4, 2)", StringComparison.Ordinal).Replace("unit karaoke", "unit group", StringComparison.Ordinal)
        })
        {
            var range = Assert.Single(Compile(script, line).Ranges);
            Assert.Equal((3, 2), (range.Utf16Start, range.Utf16Length));
        }
        Assert.Single(Compile(SOURCE.Replace("unit karaoke", "unit group", StringComparison.Ordinal),
            new() { Text = "星光" }).Channels);
    }

    [Fact]
    public void AParameterNamedKaraokeKeepsItsExistingUnitMeaning()
    {
        var source = GROUPED.Replace("short-clip compress", "short-clip compress\nvar karaoke = \"grapheme\"", StringComparison.Ordinal);
        var line = new SubtitleLine { Text = "星光", Karaoke = [Group(0, 2, 0, 500)] };
        Assert.Equal(2, Compile(source, line).Ranges.Length);
        Assert.Single(Compile(source.Replace("unit karaoke", "unit \"karaoke\"", StringComparison.Ordinal), line).Ranges);
    }

    [Fact]
    public void DocumentedBounceFollowsTheOriginalClocksAndFallsBackOnlyWithoutActiveGroups()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "grouped-karaoke.aegifx"));
        var line = new SubtitleLine
        {
            Text = "夜空中最亮的星",
            Karaoke = [Group(0, 2, 0, 500), Group(2, 1, 500, 700), Group(3, 2, 700, 1500), Group(5, 2, 1500, 2000)]
        };
        var result = Compile(source, line);
        Assert.Equal(4, result.Ranges.Length);
        Assert.Equal(4, result.Channels.Length);
        for (var index = 0; index < line.Karaoke.Length; index++)
        {
            var group = line.Karaoke[index];
            var range = result.Ranges[index];
            var channel = result.Channels[index];
            Assert.Equal((group.Utf16Start, group.Utf16Length), (range.Utf16Start, range.Utf16Length));
            Assert.Equal(range.Id, channel.Target.TextRangeId);
            Assert.Equal((group.Start, group.End), (channel.Start, channel.End));
            Assert.Equal(new ScenePoint(0, -20),
                SceneEvaluator.EvaluateVectorTrack(channel.Offset, (group.Start + group.End) / 2));
        }
        var fallback = Compile(source, line with { InactiveKaraoke = line.Karaoke, Karaoke = [] });
        Assert.Empty(fallback.Ranges);
        var fade = Assert.Single(fallback.Channels);
        Assert.Equal(AnimationProperty.OPACITY, fade.Target.Property);
        Assert.Equal(new MediaTime(3, 10), fade.End);
        var plain = line with { Karaoke = [] };
        var layer = new ProjectLayer { SubtitleId = plain.Id, End = plain.End, Opacity = 0.8,
            Effects = [new() { Source = source, End = plain.End }] };
        Assert.Equal(0.4, SceneEvaluator.EvaluateLayer(layer, plain, new(3, 20)).Opacity, 10);
        Assert.Equal(0.8, SceneEvaluator.EvaluateLayer(layer, plain, new(1)).Opacity, 10);
        Assert.Empty(Compile(GROUPED, line with { Karaoke = [] }).Channels);
    }

    [Fact]
    public void DocumentedDurationBranchesChooseTheTwoThresholdsAndFastNotes()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "grouped-karaoke-duration.aegifx"));
        var line = new SubtitleLine
        {
            Text = "夜空中的星",
            Karaoke = [Group(0, 2, 0, 500), Group(2, 1, 500, 700), Group(3, 2, 700, 800)]
        };
        var channels = Compile(source, line).Channels;
        Assert.Equal([AnimationProperty.SCALE, AnimationProperty.POSITION, AnimationProperty.SCALE],
            channels.Select(channel => channel.Target.Property));
        Assert.Equal(new ScenePoint(1.3, 1.3), SceneEvaluator.EvaluateVectorTrack(channels[0].Multiplier, new(1, 4)));
        Assert.Equal(new ScenePoint(0, -12), SceneEvaluator.EvaluateVectorTrack(channels[1].Offset, new(3, 5)));
        Assert.Equal(new ScenePoint(1.1, 1.1), SceneEvaluator.EvaluateVectorTrack(channels[2].Multiplier, new(3, 4)));
    }

    [Fact]
    public void TimingsAreRelativeToTheVisibleClipWhileCropsKeepTheFullNonlinearPhase()
    {
        const string SOURCE = """
            effect "phase" version 3
            short-clip compress
            scope lyrics subtitle
                unit karaoke
                if group.start == -250ms and group.end == 750ms and group.duration == 1s
                    segment move flex 1
                        at 0 rotation base power(2)
                        at 1 rotation offset(100)
                    end
                end
            end
            """;
        var line = new SubtitleLine { Text = "月", Start = new(8), End = new(9), Karaoke = [Group(0, 1, 250, 1250)] };
        var clipped = Assert.Single(Compile(SOURCE, line, new(1, 2), new(3, 4), new(1)).Channels);
        Assert.Equal((new MediaTime(3, 4), new MediaTime(1)), (clipped.Start, clipped.End));
        Assert.Equal(25, SceneEvaluator.EvaluateScalarTrack(clipped.Offset, new(3, 4)), 10);
        Assert.Equal(39.0625, SceneEvaluator.EvaluateScalarTrack(clipped.Offset, new(7, 8)), 10);
        Assert.Empty(Compile(SOURCE, line, new(1, 2), new(5, 4)).Channels);
    }

    [Fact]
    public void OrderChangesIndicesWithoutShiftingOverlappingOrOutOfOrderTimings()
    {
        var source = GROUPED.Replace("unit karaoke", "unit karaoke\norder reverse", StringComparison.Ordinal)
            .Replace("offset(90)", "offset(group.count + group.index)", StringComparison.Ordinal);
        var line = new SubtitleLine
        {
            Text = "甲乙丙丁",
            Karaoke = [Group(0, 1, 800, 1400), Group(1, 1, 100, 1000), Group(3, 1, 1500, 1600)]
        };
        var plan = Compile(source, line, end: new(3, 2));
        Assert.Equal([1, 0], plan.Ranges.Select(range => range.Utf16Start));
        Assert.Equal([new MediaTime(1, 10), new MediaTime(4, 5)], plan.Channels.Select(channel => channel.Start));
        Assert.Equal([4d, 5d], plan.Channels.Select(channel => channel.Offset.Keyframes[^1].Value.Scalar));
    }

    [Fact]
    public void ClippingInsideTheDelayConsumesNoTemporaryRange()
    {
        var line = new SubtitleLine { Text = "星光", Karaoke = [Group(0, 2, 0, 1000)] };
        var source = GROUPED.Replace("unit karaoke", "unit karaoke\ndelay 500ms", StringComparison.Ordinal);
        var plan = Compile(source, line, end: new(1, 2));
        Assert.Empty(plan.Channels);
        Assert.Empty(plan.Ranges);
    }

    [Fact]
    public void DelayRepeatAndFlexCyclesCompressIndependentlyForEachGroup()
    {
        const string SOURCE = """
            effect "tempo" version 3
            short-clip compress
            scope lyrics current
                unit karaoke
                delay 100ms
                stagger 0s
                segment lift fixed 50ms repeat 2 pingpong
                    at 0 rotation base
                    at 1 rotation offset(10)
                end
                segment swing flex 1 cycle 200ms pingpong
                    at 0 rotation base
                    at 1 rotation offset(20)
                end
            end
            """;
        var line = new SubtitleLine
        {
            Text = "甲乙丙", Karaoke = [Group(0, 1, 0, 250), Group(1, 1, 500, 1300),
                new(2, 1, new(3, 2), new(1500001, 1000000), SceneColor.White)]
        };
        var channels = Compile(SOURCE, line).Channels;
        Assert.Equal(6, channels.Length);
        Assert.Equal((new MediaTime(1, 20), new MediaTime(3, 20)), (channels[0].Start, channels[0].End));
        Assert.Equal((new MediaTime(3, 20), new MediaTime(1, 4)), (channels[1].Start, channels[1].End));
        Assert.Equal((new MediaTime(3, 5), new MediaTime(4, 5)), (channels[2].Start, channels[2].End));
        Assert.Equal((new MediaTime(4, 5), new MediaTime(13, 10)), (channels[3].Start, channels[3].End));
        Assert.Equal(20, SceneEvaluator.EvaluateScalarTrack(channels[3].Offset, new(11, 10)));
        Assert.Equal(0, SceneEvaluator.EvaluateScalarTrack(channels[3].Offset, new(5, 4)));
        Assert.Equal(line.Karaoke[^1].End, channels[^1].End);
        var reject = SOURCE.Replace("compress", "reject", StringComparison.Ordinal);
        Assert.Throws<EffectScriptException>(() => Compile(reject, line));
        Assert.Equal(2, Compile(reject, line, start: new(7, 10), end: new(1)).Channels.Length);
        var error = Assert.Throws<EffectScriptException>(() => EffectScriptParser.Parse(SOURCE.Replace("stagger 0s", "stagger 1ms", StringComparison.Ordinal)));
        Assert.Equal(6, error.Line);
        var parameterized = SOURCE.Replace("scope lyrics", "var spacing = 1ms\nscope lyrics", StringComparison.Ordinal)
            .Replace("stagger 0s", "stagger spacing", StringComparison.Ordinal);
        Assert.Equal(7, Assert.Throws<EffectScriptException>(() => Compile(parameterized, line)).Line);
    }

    [Fact]
    public void CachedPlansDependOnlyOnTheTimingInputsReadByTheirScripts()
    {
        var line = new SubtitleLine { Text = "星光" };
        var byParameter = GROUPED.Replace("short-clip compress", "short-clip compress\nvar mode = \"karaoke\"", StringComparison.Ordinal)
            .Replace("unit karaoke", "unit mode", StringComparison.Ordinal);
        var ordinary = GROUPED.Replace("unit karaoke", "unit grapheme", StringComparison.Ordinal);
        var conditional = ordinary.Replace("scope lyrics", "if clip.hasKaraoke\nscope lyrics", StringComparison.Ordinal) + "\nend";
        var layer = new ProjectLayer
        {
            SubtitleId = line.Id, End = line.End,
            Effects = [new() { Source = byParameter, End = line.End }, new() { Source = ordinary, End = line.End },
                new() { Source = conditional, End = line.End }]
        };
        var cache = new EffectCompilationCache();
        PreparedProjectScene Prepare(SubtitleLine subtitle) =>
            new(new() { Subtitles = [subtitle], Layers = [layer] }, cache);

        Prepare(line);
        Assert.Equal(3, cache.CompilationCount);
        var timed = line with { Karaoke = [Group(0, 2, 0, 500)] };
        var prepared = Prepare(timed);
        Assert.Equal(5, cache.CompilationCount);
        for (var index = 0; index < 10; index++)
        {
            SceneEvaluator.Evaluate(prepared, new(index, 10));
        }
        Prepare(timed with { Karaoke = [timed.Karaoke[0] with { HighlightColor = SceneColor.Black }] });
        Assert.Equal(5, cache.CompilationCount);
        Prepare(timed with { Karaoke = [timed.Karaoke[0] with { End = new(2, 3) }] });
        Assert.Equal(6, cache.CompilationCount);
        Prepare(timed with { Karaoke = [timed.Karaoke[0] with { Utf16Length = 1 }] });
        Assert.Equal(7, cache.CompilationCount);
        Prepare(line with { InactiveKaraoke = timed.Karaoke });
        Assert.Equal(7, cache.CompilationCount);
    }

    private static KaraokeSegment Group(int start, int length, int fromMs, int toMs) =>
        new(start, length, new(fromMs, 1000), new(toMs, 1000), SceneColor.White);

    private static CompiledEffectScript Compile(string source, SubtitleLine line, MediaTime origin = default,
        MediaTime? start = null, MediaTime? end = null)
    {
        var layer = new ProjectLayer { SubtitleId = line.Id, Start = line.Start, End = line.End, AnimationOffset = origin };
        var effect = new EffectInstance { Source = source, Start = start ?? origin, End = end ?? (origin + line.End - line.Start) };
        return EffectScriptCompiler.CompileInstance(EffectScriptParser.Parse(source), effect, layer, line);
    }
}
