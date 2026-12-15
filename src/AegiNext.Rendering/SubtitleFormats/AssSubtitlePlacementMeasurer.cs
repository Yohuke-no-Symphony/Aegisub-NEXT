using AegiNext.Core.Projects;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Rendering.SubtitleFormats;

/// <summary>By sharing the subtitle renderer, the actual formatting metrics required for ASS export can be provided.</summary>
public sealed class AssSubtitlePlacementMeasurer : ISubtitlePlacementMeasurer, IDisposable
{
    private readonly ProjectSceneRenderer renderer;

    /// <summary>Use the specified project resource directory and optional font directory to create the exported typesetting measurer.</summary>
    public AssSubtitlePlacementMeasurer(string projectDirectory, SystemFontCatalog? fontCatalog = null)
    {
        renderer = new(new DirectoryProjectAssetResolver(projectDirectory), fontCatalog);
    }

    /// <summary>Obtain the necessary positioning, pivot points, and text boundaries for ASS conversion based on the actual subtitle layout.</summary>
    public SubtitlePlacementMetrics Measure(ProjectDocument document, SubtitleLine line)
    {
        var layout = renderer.MeasureSubtitleTextLayout(document, line);
        return new(new(layout.BasePosition.X, layout.BasePosition.Y), new(layout.Pivot.X, layout.Pivot.Y),
            new(layout.Bounds.Left, layout.Bounds.Top), new(layout.Bounds.Width, layout.Bounds.Height));
    }

    /// <summary>Release the layout and font resources used for this subtitle export.</summary>
    public void Dispose()
    {
        renderer.Dispose();
    }
}
