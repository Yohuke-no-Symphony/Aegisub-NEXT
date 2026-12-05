using System.Globalization;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;

namespace AegiNext.Desktop.Panels.Preview;

internal readonly record struct PreviewTransportTime(MediaTime Position, MediaTime? Duration)
{
    private static readonly MediaTimeBase secondsTimeBase = new(1, 1);

    public string ElapsedPrecise => WorkbenchSession.FormatTime(Position);

    public string DurationPrecise => WorkbenchSession.FormatTime(Duration ?? MediaTime.Zero);

    public string DurationClock => FormatClock((Duration ?? MediaTime.Zero).ToTimestamp(secondsTimeBase, MediaTimeRounding.CEILING).Value);

    public string Full => $"{ElapsedPrecise} / {(Duration is { } end ? WorkbenchSession.FormatTime(end) : "--:--")}";

    public string Elapsed => FormatClock(Position.ToTimestamp(secondsTimeBase, MediaTimeRounding.FLOOR).Value);

    public string Remaining => TimeLeft is { } left
        ? "-" + FormatClock(left.ToTimestamp(secondsTimeBase, MediaTimeRounding.CEILING).Value) : "--:--";

    public string RemainingPrecise => TimeLeft is { } left ? "-" + WorkbenchSession.FormatTime(left) : "--:--";

    private MediaTime? TimeLeft => Duration is { } end ? end - Position : null;

    private static string FormatClock(long wholeSeconds)
    {
        var seconds = Math.Max(0, wholeSeconds);
        return seconds >= 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");
    }
}
