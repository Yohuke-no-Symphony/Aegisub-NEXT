using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private Guid? soloTrackId;
    private Guid? soloDocumentId;
    private double? verticalOffsetBeforeSolo;

    /// <summary>Requesting the Solo to switch to a stable track, only changing the timeline projection.</summary>
    public event EventHandler<TimelineTrackSoloEventArgs>? TrackSoloRequested;

    public Guid? SoloTrackId
    {
        get => soloTrackId;
        set
        {
            var next = value is { } id && document.Tracks.Any(track => track.Id == id) ? value : null;
            if (soloTrackId == next)
            {
                return;
            }

            CancelDrag();
            if (soloTrackId is null && next.HasValue)
            {
                verticalOffsetBeforeSolo = viewport.VerticalOffset;
            }
            soloTrackId = next;
            soloDocumentId = next.HasValue ? document.Id : null;
            RebuildRows();
            var offset = next is null ? verticalOffsetBeforeSolo ?? viewport.VerticalOffset : viewport.VerticalOffset;
            if (next is null)
            {
                verticalOffsetBeforeSolo = null;
            }
            SetViewport(viewport with { VerticalOffset = offset }, duration);
            InvalidateVisual();
        }
    }

    private bool IsTrackVisible(Guid trackId) => SoloTrackId is null || SoloTrackId == trackId;

    private void ValidateTrackSoloDocument(ProjectDocument value)
    {
        if (soloTrackId is { } solo && (soloDocumentId != value.Id || !value.Tracks.Any(track => track.Id == solo)))
        {
            soloTrackId = null;
            soloDocumentId = null;
            if (verticalOffsetBeforeSolo is { } offset)
            {
                viewport = viewport with { VerticalOffset = offset };
            }
            verticalOffsetBeforeSolo = null;
        }
    }
}
