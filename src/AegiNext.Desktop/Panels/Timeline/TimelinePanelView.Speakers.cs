using System.ComponentModel;
using AegiNext.Desktop.Controls;
using Avalonia.Threading;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed partial class TimelinePanelView
{
    private void OnSpeakerPreviewChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnSpeakerPreviewChanged(sender, e));
        }
        else if (!disposed)
        {
            viewModel.SpeakerReview.Refresh();
        }
    }

    private void OnSpeakerAnalysisStatusChanged(object? sender, EventArgs e)
    {
        if (!disposed)
        {
            viewModel.SpeakerReview.RefreshAnalysisStatus();
        }
    }

    private void OnSpeakerTurnSelected(object? sender, TimelineSelectionEventArgs e) =>
        viewModel.SpeakerReview.SelectPreview(e.Id, e.SelectedIds);

    private void OnSpeakerAvailabilityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(session.ViewModel.IsBusy) or nameof(session.ViewModel.Preview.CanSeek))
        {
            viewModel.SpeakerReview.RefreshAvailability();
        }
    }

    private void OnSpeakerReviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        var review = viewModel.SpeakerReview;
        if (e.PropertyName is nameof(review.Rows) or nameof(review.SelectedTurnId) or nameof(review.AreSpeakerRowsVisible) or nameof(review.EditSelection))
        {
            timeline.SetSpeakerRows(review.Rows, review.SelectedTurnId, review.AreSpeakerRowsVisible, review.EditSelection);
        }
    }
}
