using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private bool suppressClipAutoSeek;

    /// <summary>When clicking on a clip, if no dragging occurs, the playback will automatically jump to the next clip. If dragging starts, the playhead will not move.</summary>
    internal MediaTime? SeekSelectedClipAfterClick() => SeekSelectedClipOnSelection();

    private MediaTime? SeekSelectedClipOnSelection()
    {
        if (suppressClipAutoSeek || !Preferences.TimelineAutoSeekEnabled || closing || IsProjectBusy || !ViewModel.Preview.CanSeek ||
            SelectedLayer is not { } layer)
        {
            return null;
        }

        _ = SeekProjectTimeAsync(layer.Start);
        return layer.Start;
    }
}
