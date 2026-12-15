using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

/// <summary>Provides static layout measurements for subtitle format conversion, which are shared with project rendering. This does not include transformations of layer animations.</summary>
public interface ISubtitlePlacementMeasurer
{
    /// <summary>Measure the complete subtitle in the verified project, including inline fonts, decorations, and automatic line wrapping. The subtitle can be a separate, unsaved projection on the canvas.</summary>
    SubtitlePlacementMetrics Measure(ProjectDocument document, SubtitleLine line);
}
