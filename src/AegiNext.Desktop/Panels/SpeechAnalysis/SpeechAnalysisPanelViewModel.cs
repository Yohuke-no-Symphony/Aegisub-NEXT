using AegiNext.Desktop.Koumori;
using AegiNext.Desktop.Panels.Timeline;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Workspace;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Panels.SpeechAnalysis;

internal sealed class SpeechAnalysisPanelViewModel : IDisposable
{
    internal SpeechAnalysisPanelViewModel(WorkbenchSession session)
    {
        Timing = new(session);
        Speakers = session.ViewModel.Timeline.SpeakerReview;
        OpenSettingsCommand = new(() => session.RequestSettingsAsync(SettingsPage.KOUMORI));
    }

    public AutoTimingViewModel Timing { get; }
    public SpeakerReviewViewModel Speakers { get; }
    public AsyncRelayCommand OpenSettingsCommand { get; }

    public void Dispose() => Timing.Dispose();
}
