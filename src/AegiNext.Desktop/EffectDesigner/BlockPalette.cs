using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.EffectDesigner;

internal static class BlockPalette
{
    public static readonly string[] Actions = ["bounce", "rise", "scale", "fade", "rotate", "move"];
    public static readonly string[] Logic = ["scope", "unit", "stagger", "delay", "order", "state", "segment", "at", "if", "for", "var"];

    public static string Label(string kind) => Localization.Get("EffectDesigner.Block." + kind);

    public static EffectDesignNode Line(string text, params EffectDesignNode[] children) =>
        new() { Kind = text.Split(' ')[0], Text = text, Children = [.. children] };

    public static ImmutableArray<EffectDesignNode> Blank() =>
        [Line($"effect \"design-{Guid.NewGuid():N}\" version 3"), Line("short-clip compress"),
            Line("scope letters current", Line("unit grapheme"), Line("stagger 60ms"),
                Line("segment motion fixed 150ms pingpong"))];

    public static EffectDesignNode Create(string kind, ImmutableArray<EffectDesignNode> nodes)
    {
        var used = nodes.Walk().Select(n => n.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1))
            .ToHashSet(StringComparer.Ordinal);
        string Unique(string prefix)
        {
            var i = 1;
            while (used.Contains(prefix + i))
            {
                i++;
            }
            return prefix + i;
        }

        var basic = kind switch
        {
            "if" => "if clip.hasKaraoke",
            "for" => $"for {Unique("i")} in range(0, 3)",
            "var" => $"var {Unique("value")} = 20",
            "scope" => $"scope {Unique("letters")} current",
            "unit" => "unit grapheme",
            "stagger" => "stagger 60ms",
            "delay" => "delay 0ms",
            "order" => "order reverse",
            "state" => "state active",
            "segment" => $"segment {Unique("motion")} fixed 300ms",
            "at" => "at 0 opacity base",
            _ => null
        };
        if (basic != null)
        {
            return Line(basic);
        }
        EffectDesignNode[] frames = kind switch
        {
            "rise" => [Line("at 0 position base ease-out"), Line("at 1 position offset(0, -20)")],
            "move" => [Line("at 0 position offset(-40, 0) ease-out"), Line("at 1 position base")],
            "scale" => [Line("at 0 scale base ease-out"), Line("at 1 scale factor(1.25, 1.25)")],
            "rotate" => [Line("at 0 rotation base"), Line("at 1 rotation offset(15)")],
            "fade" => [Line("at 0 opacity 0 ease-out"), Line("at 1 opacity base")],
            _ => [Line("at 0 position base ease-out"), Line("at 0.5 position offset(0, -20) ease-in"), Line("at 1 position base")]
        };
        return new() { Kind = "group", Text = Label(kind), Children = [.. frames] };
    }
}
