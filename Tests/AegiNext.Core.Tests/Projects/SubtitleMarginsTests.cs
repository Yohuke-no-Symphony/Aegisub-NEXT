using AegiNext.Core.Projects;

namespace AegiNext.Core.Tests.Projects;

/// <summary>Verify the independent values, default settings, and automatic positioning of left/right and vertical margins.</summary>
public sealed class SubtitleMarginsTests
{
    /// <summary>By default, a 40-pixel margin is used to maintain the original style.</summary>
    [Fact]
    public void DefaultsKeepFortyPixelMarginsAndValuesCompareStructurally()
    {
        Assert.Equal(new SubtitleMargins(40, 40, 40), new SubtitleMargins());
        Assert.Equal(new SubtitleMargins(40, 40, 40), new SubtitleStyle().Margins);
        Assert.Equal(new SubtitleMargins(12, 27, 9), new SubtitleMargins(12, 27, 9));
        Assert.NotEqual(new SubtitleMargins(12, 27, 9), new SubtitleMargins(27, 12, 9));
    }

    /// <summary>The nine-square grid is positioned horizontally, at the center of the available area defined by the left and right margins.</summary>
    [Theory]
    [InlineData(TextAlignment.TOP_LEFT, 0, 0, 12, 9)]
    [InlineData(TextAlignment.TOP_CENTER, 0.5, 0, -7.5, 9)]
    [InlineData(TextAlignment.TOP_RIGHT, 1, 0, -27, 9)]
    [InlineData(TextAlignment.MIDDLE_LEFT, 0, 0.5, 12, 0)]
    [InlineData(TextAlignment.MIDDLE_CENTER, 0.5, 0.5, -7.5, 0)]
    [InlineData(TextAlignment.MIDDLE_RIGHT, 1, 0.5, -27, 0)]
    [InlineData(TextAlignment.BOTTOM_LEFT, 0, 1, 12, -9)]
    [InlineData(TextAlignment.BOTTOM_CENTER, 0.5, 1, -7.5, -9)]
    [InlineData(TextAlignment.BOTTOM_RIGHT, 1, 1, -27, -9)]
    public void AlignmentUsesEachMarginWithoutLosingTheHorizontalCenter(TextAlignment alignment,
        double anchorX, double anchorY, double offsetX, double offsetY)
    {
        var position = SubtitlePosition.FromAlignment(alignment, new(12, 27, 9));

        Assert.Equal(new ScenePoint(anchorX, anchorY), position.Anchor);
        Assert.Equal(position.Anchor, position.Pivot);
        Assert.Equal(new ScenePoint(offsetX, offsetY), position.Offset);
    }

    /// <summary>Each margin is maintained at its original limited non-negative pixel budget.</summary>
    [Theory]
    [InlineData(-0.01)]
    [InlineData(32768.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void EveryMarginMustRemainFiniteAndWithinItsPixelBudget(double value)
    {
        foreach (var margins in new[]
                 {
                     new SubtitleMargins(value, 40, 40),
                     new SubtitleMargins(40, value, 40),
                     new SubtitleMargins(40, 40, value)
                 })
        {
            Assert.Throws<InvalidDataException>(() => ProjectValidator.ValidateSubtitleStyle(new() { Margins = margins }));
        }
    }

    /// <summary>The zero-sum budgets cover all the original maximum budgets that are still valid for independent margins.</summary>
    [Fact]
    public void ZeroAndMaximumMarginsRemainValidIndependently()
    {
        ProjectValidator.ValidateSubtitleStyle(new() { Margins = new(0, 32768, 9.25) });
        ProjectValidator.ValidateSubtitleStyle(new() { Margins = default });
    }
}
