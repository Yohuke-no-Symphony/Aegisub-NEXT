using System.Globalization;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Editing;

internal static class TimelineDragOffsetText
{
    internal static string Format(MediaTime offset)
    {
        var milliseconds = Math.Round(offset.Numerator * 1_000m / offset.Denominator, MidpointRounding.AwayFromZero);
        if (milliseconds == 0)
        {
            return "0ms";
        }

        var sign = milliseconds < 0 ? "-" : "+";
        var absolute = Math.Abs(milliseconds);
        if (absolute < 1_000)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{sign}{absolute:0}ms");
        }
        if (absolute < 60_000)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{sign}{absolute / 1_000:0.000}s");
        }

        var minutes = decimal.Truncate(absolute / 60_000);
        var seconds = absolute % 60_000 / 1_000;
        return minutes < 60
            ? string.Create(CultureInfo.InvariantCulture, $"{sign}{minutes:0}:{seconds:00.000}")
            : string.Create(CultureInfo.InvariantCulture, $"{sign}{decimal.Truncate(minutes / 60):0}:{minutes % 60:00}:{seconds:00.000}");
    }
}
