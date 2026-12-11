using System.Globalization;

namespace AegiNext.Desktop.Automation;

internal sealed class McpWhisperBatchProgress(IReadOnlyList<string> relativeOutputBases, Action<double> report)
{
    private const string PERCENT_PREFIX = "whisper_print_progress_callback: progress =";
    private readonly string[] outputMarkers = relativeOutputBases.Select(path => $"output_json: saving output to '{path}.json'").ToArray();
    private int completed;
    private int previousPercent;

    internal bool Observe(string line)
    {
        if (completed == outputMarkers.Length)
        {
            return false;
        }

        if (line == outputMarkers[completed])
        {
            completed++;
            previousPercent = 0;
            report(completed);
            return true;
        }

        if (!line.StartsWith(PERCENT_PREFIX, StringComparison.Ordinal) || !line.EndsWith('%') ||
            !int.TryParse(line.AsSpan(PERCENT_PREFIX.Length, line.Length - PERCENT_PREFIX.Length - 1).Trim(),
                NumberStyles.None, CultureInfo.InvariantCulture, out var percent) || percent <= previousPercent || percent > 100)
        {
            return false;
        }

        previousPercent = percent;
        report(completed + Math.Min(percent, 99) / 100d);
        return true;
    }
}
