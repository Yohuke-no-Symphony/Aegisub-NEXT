using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Testing.SubtitleFormats;

internal sealed class FixedSubtitlePlacementMeasurer(SubtitlePlacementMetrics metrics) : ISubtitlePlacementMeasurer
{
    /// <summary>Return the layout metrics that are independent of the font environment, and verify the geometric calculations at the conversion layer.</summary>
    public SubtitlePlacementMetrics Measure(ProjectDocument document, SubtitleLine line) => metrics;
}
