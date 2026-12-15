using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Editing;

/// <summary>The color dialog boxes share the most recent usage records and fixed positions for saving colors.</summary>
public sealed record ColorPalette
{
    public const int COLUMNS = 10;
    public const int SLOT_COUNT = COLUMNS * 2;

    public ImmutableArray<SceneColor> Recent { get; init; } = [];
    public ImmutableArray<SceneColor?> Saved { get; init; } = [];

    internal ColorPalette Remember(SceneColor color) => this with
    {
        Recent = Recent.Prepend(color).DistinctBy(SceneColorConversion.ToColor).Take(COLUMNS).ToImmutableArray()
    };

    internal ColorPalette SetSlot(int index, SceneColor? color)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SLOT_COUNT);
        var saved = Saved.ToBuilder();
        if (saved.Count < SLOT_COUNT)
        {
            saved.Count = SLOT_COUNT;
        }
        saved[index] = color;
        return this with { Saved = saved.ToImmutable() };
    }
}
