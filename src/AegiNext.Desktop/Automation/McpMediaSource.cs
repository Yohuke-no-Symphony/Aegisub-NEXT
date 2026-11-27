using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Rendering.Fonts;

namespace AegiNext.Desktop.Automation;

internal sealed record McpMediaSource(ProjectDocument Document, ProjectMediaBinding Binding, string SourcePath,
    string ProjectDirectory, string ArtifactRoot, MediaTime Duration, long ProjectGeneration, long MediaEpoch,
    long FileLength, DateTime FileModified, SystemFontCatalog? Fonts)
{
    internal MediaTimelineMapping Mapping => new(Binding.MediaOrigin);
}
