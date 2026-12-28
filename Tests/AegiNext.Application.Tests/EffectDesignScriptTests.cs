using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Tests;

public sealed class EffectDesignScriptTests
{
    [Fact]
    public void VisualEditsPreserveCommentsWhenAddingAndRemovingDirectives()
    {
        const string ORIGINAL = "# intro\neffect \"notes\" version 3\nshort-clip compress # policy\n" +
            "scope sample current\n    # timing\n    segment enter fixed 100ms\n        at 0 opacity base # initial\n    end\nend";
        var clean = EffectDesignScript.Export(EffectDesignScript.Import(ORIGINAL));
        var extended = clean.Replace("at 0 opacity base", "at 0 opacity base\n        at 1 opacity 0", StringComparison.Ordinal);
        var source = EffectDesignScript.PreserveFormatting(ORIGINAL, extended);
        Assert.StartsWith("# intro\n", source);
        Assert.Contains("short-clip compress # policy", source);
        Assert.Contains("# timing", source);
        Assert.Contains("at 0 opacity base # initial", source);
        Assert.Equal(extended, EffectDesignScript.Export(EffectDesignScript.Import(source)));
        var removed = extended.Replace("        at 0 opacity base\n", "", StringComparison.Ordinal);
        var updated = EffectDesignScript.PreserveFormatting(source, removed);
        Assert.Contains("# initial", updated);
        Assert.Equal(removed, EffectDesignScript.Export(EffectDesignScript.Import(updated)));
    }

    [Fact]
    public void EveryBuiltinRoundTripsWithAndWithoutTimingAndRetainsCompiledKeyframes()
    {
        foreach (var template in BuiltinEffectScripts.Templates)
        {
            var exported = EffectDesignScript.Export(EffectDesignScript.Import(template.Source));
            var parsed = EffectScriptParser.Parse(exported);
            Assert.Equal(template.Script.Id, parsed.Id);
            Assert.Equal(template.Script.ShortClipPolicy, parsed.ShortClipPolicy);
            Assert.Equal(template.Script.Parameters.Select(p => (p.Name, p.Label, p.DefaultValue)),
                parsed.Parameters.Select(p => (p.Name, p.Label, p.DefaultValue)));
            foreach (var duration in new MediaTime[] { new(599, 1000), new(3, 5), new(2) })
            {
                var line = new SubtitleLine { Text = "夜空 星光", End = duration };
                Compare(line);
                Compare(line with { Karaoke = [new(0, 2, new(0), duration, SceneColor.White)] });

                void Compare(SubtitleLine subtitle)
                {
                    var layer = new ProjectLayer { Kind = LayerKind.SUBTITLE, End = duration, SubtitleId = subtitle.Id };
                    var instance = new EffectInstance { Source = template.Source, End = duration };
                    var expected = EffectScriptCompiler.CompileInstance(template.Script, instance, layer, subtitle);
                    var actual = EffectScriptCompiler.CompileInstance(parsed, instance with { Source = exported }, layer, subtitle);
                    Assert.Equal(expected.Ranges.ToArray(), actual.Ranges.ToArray());
                    Assert.Equal(expected.Channels.Length, actual.Channels.Length);
                    foreach (var (left, right) in expected.Channels.Zip(actual.Channels))
                    {
                        Assert.Equal((left.Target, left.Start, left.End), (right.Target, right.Start, right.End));
                        Assert.Equal(left.Multiplier.Keyframes.ToArray(), right.Multiplier.Keyframes.ToArray());
                        Assert.Equal(left.Offset.Keyframes.ToArray(), right.Offset.Keyframes.ToArray());
                    }
                }
            }
        }
    }

    [Fact]
    public void OrderedHeaderInactiveAlternativesAndExactLoopProgressSurviveTheConversion()
    {
        const string SOURCE = """
            # Header
            effect "ordered" version 3
            var text = "a#b" label "x # y"  # disregard
            short-clip compress
            var angle = 12 suggest ["Small":6, "Medium":12]
            if false
            elif text == "a#b"
                scope letters current
                    unit grapheme
                    segment spin flex 1
                        for point in range(0, 4)
                            at point / 3 rotation offset(angle * (1 - 2 * (group.index % 2)))
                        end
                    end
                end
            elif false
            else
            end
            """;
        var nodes = EffectDesignScript.Import(SOURCE);
        Assert.Equal(["effect", "var", "short-clip", "var", "if"], nodes.Select(n => n.Kind));
        Assert.Equal("var text = \"a#b\" label \"x # y\"", nodes[1].Text);
        var branch = Assert.Single(nodes[^1].Alternative);
        Assert.Equal("elif", branch.Kind);
        Assert.True(Assert.Single(branch.Alternative).HasElse);
        var output = EffectDesignScript.Export(nodes, out var lines);
        var key = branch.Children[0].Children[1].Children[0].Children[0];
        Assert.Equal(key.Id, lines[11]);
        Assert.Contains("at point / 3 rotation offset(angle * (1 - 2 * (group.index % 2)))", output);
        Assert.EndsWith("elif false\nelse\nend", output);
        var subtitle = new SubtitleLine { Text = "AB", End = new(1) };
        var layer = new ProjectLayer { End = new(1), SubtitleId = subtitle.Id };
        var compiled = EffectScriptCompiler.CompileInstance(EffectScriptParser.Parse(output),
            new() { Source = output, End = new(1) }, layer, subtitle);
        Assert.Equal([12d, -12d], compiled.Channels.Select(channel => channel.Offset.Keyframes[1].Value.Scalar));
        Assert.All(compiled.Channels, channel => Assert.Equal(new MediaTime(1, 3), channel.Offset.Keyframes[1].Time));
    }

    [Fact]
    public void NestedCustomBlocksFlattenWhileFailedDraftsKeepTheirSourceLocation()
    {
        var nodes = EffectDesignScript.Import(BuiltinEffectScripts.Get("karaoke-lift").Source);
        var original = EffectDesignScript.Export(nodes);
        var group = new EffectDesignNode { Kind = "group", Text = "弹跳", Children = [nodes[^1]] };
        var wrapped = nodes.SetItem(nodes.Length - 1, group with { Children = [group] });
        Assert.Equal(original, EffectDesignScript.Export(wrapped));
        var incomplete = nodes.SetItem(nodes.Length - 1, nodes[^1] with { Text = "if missing" });
        var draft = EffectDesignScript.ExportUnchecked(incomplete, out var map);
        Assert.Contains("if missing", draft);
        var error = Assert.Throws<EffectScriptException>(() => EffectDesignScript.Export(incomplete));
        Assert.Equal(nodes[^1].Id, map[error.Line]);
        Assert.Equal(original, EffectDesignScript.Export(nodes));
    }

    [Fact]
    public void ACompactSourceCloseToTheCharacterLimitCanStillBeExported()
    {
        const string PREFIX = "effect \"large\" version 3\nshort-clip compress\nif true\nif \"";
        const string SUFFIX = "\" == \"X\"\nend\nend";
        var source = PREFIX + new string('x', EffectScriptParser.MAXIMUM_SOURCE_CHARACTERS - PREFIX.Length - SUFFIX.Length) + SUFFIX;
        Assert.Equal(source, EffectDesignScript.Export(EffectDesignScript.Import(source)));
    }
}
