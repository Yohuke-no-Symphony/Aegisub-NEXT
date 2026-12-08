using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Tests;

public sealed class TimelineDragOffsetTextTests
{
    [Theory]
    [InlineData(0, 1, "0ms")]
    [InlineData(-300, 1_000, "-300ms")]
    [InlineData(3_139, 1_000, "+3.139s")]
    [InlineData(-89_122, 1_000, "-1:29.122")]
    [InlineData(3_661_122, 1_000, "+1:01:01.122")]
    [InlineData(-1, 2_000, "-1ms")]
    [InlineData(119_999, 2_000, "+1:00.000")]
    public void UsesSignedMillisecondsAndStableUnits(long numerator, long denominator, string expected)
    {
        Assert.Equal(expected, TimelineDragOffsetText.Format(new MediaTime(numerator, denominator)));
    }
}
