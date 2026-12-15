using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.SubtitleFormats.Tests;

internal sealed class RecordingSubtitlePlacementMeasurer(SubtitlePlacementMetrics metrics) : ISubtitlePlacementMeasurer
{
    internal ProjectDocument? Document { get; private set; }
    internal SubtitleLine? Line { get; private set; }

    /// <summary>Records the actual measured values received, and returns fixed measurements.</summary>
    public SubtitlePlacementMetrics Measure(ProjectDocument document, SubtitleLine line)
    {
        Document = document;
        Line = line;
        return metrics;
    }
}
