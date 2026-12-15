using AegiNext.Media.Preview;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Rendering;

namespace AegiNext.Desktop.Controllers;

/// <summary>
/// A UI update that has been validated; retains the image when the frame is empty, as explicitly requested by ClearFrame.
/// </summary>
public sealed record VideoPreviewUpdate(VideoPreviewSnapshot Snapshot, SdrVideoFrame? Frame, bool ClearFrame)
{
    public SdrVideoFrame? BackgroundFrame { get; init; }
    public ProjectDocument? CompositionDocument { get; init; }
    public MediaTime? CompositionTime { get; init; }
    public bool IsInteractiveComposition { get; init; }
    internal bool ComposeOnCanvas { get; init; }
    internal CancellationToken PlaybackPresentationLifetime { get; init; }
    internal PlaybackPauseHandoff? PauseHandoff { get; init; }
    public bool IsTransientPreview { get; init; }
    public MediaTime? SourceFrameTime { get; init; }
    public MediaTime? SourceFrameEnd { get; init; }
    public MediaTime? RequestedPosition { get; init; }
}
