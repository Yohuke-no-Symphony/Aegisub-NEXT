using AegiNext.Core.Projects;
using AegiNext.Desktop.Rendering;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private long previewQualityRevision;
    private bool previewCanvasAvailable;

    internal ProjectPreviewState GetPreviewState()
    {
        var state = Volatile.Read(ref previewState);
        return Volatile.Read(ref previewCanvasAvailable) ? state with { CanComposeOnCanvas = true } : state;
    }

    internal void SetPreviewCanvasAvailable(bool available) => Volatile.Write(ref previewCanvasAvailable, available);

    private ProjectPreviewState CreatePreviewState(ProjectDocument? document = null) => new(document ?? PreviewDocument, ProjectDirectory, ProjectPosition,
        playback.UsesInteractiveQuality, Preferences.PreviewQuality, previewQualityRevision);
}
