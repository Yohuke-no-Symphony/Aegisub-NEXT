using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using AegiNext.Desktop.Workspace;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Controls;
using AegiNext.Core.Timing;
using AegiNext.Media.Analysis;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Panels.Preview;

internal sealed class PreviewPanelViewModel : ObservableObject
{
    private readonly WorkbenchSession session;
    private ScenePreviewState scene = new(new(), null, MediaTime.Zero, CanvasEditMode.POSITION, Path.GetTempPath(), false);
    private string fileTitle = string.Empty;
    private PreviewTransportTime time;
    private string playLabel = string.Empty;
    private string emptyLabel = string.Empty;
    private bool isOpening;
    private bool canPlay;
    private bool canSeek;
    private bool hasFrame;
    private double position;
    private double duration = 1;
    private double volume = 1;
    private bool isMuted;
    private bool isPlaying;
    private bool isLoopPlaybackEnabled;
    private bool isCatchingUp;
    private string muteLabel = string.Empty;
    private string volumeLabel = string.Empty;
    private bool isScrubbing;
    private bool isMaskSnapEnabled = true;
    private PreviewQualityChoice[] qualityChoices = [];
    private PreviewQualityChoice? selectedQuality;
    private string qualityLabel = string.Empty;

    internal PreviewPanelViewModel(WorkbenchSession session)
    {
        this.session = session;
    }

    public ScenePreviewState Scene
    {
        get => scene;
        set
        {
            if (SetProperty(ref scene, value))
            {
                OnPropertyChanged(nameof(ShowEmptyHint));
            }
        }
    }

    public bool ShowEmptyHint => !HasFrame && Scene.Document.Layers.IsEmpty;

    public bool IsMaskSnapEnabled
    {
        get => isMaskSnapEnabled;
        internal set => SetProperty(ref isMaskSnapEnabled, value);
    }

    public PreviewQualityChoice[] QualityChoices
    {
        get => qualityChoices;
        private set => SetProperty(ref qualityChoices, value);
    }

    public PreviewQualityChoice? SelectedQuality
    {
        get => selectedQuality;
        set => SetProperty(ref selectedQuality, value);
    }

    public string QualityLabel
    {
        get => qualityLabel;
        private set => SetProperty(ref qualityLabel, value);
    }

    internal void RefreshQualities(PreviewQuality quality)
    {
        QualityChoices =
        [
            new(PreviewQuality.LOWEST, Localization.Get("Preview.QualityLowest")),
            new(PreviewQuality.LOW, Localization.Get("Preview.QualityLow")),
            new(PreviewQuality.STANDARD, Localization.Get("Preview.QualityStandard")),
            new(PreviewQuality.HIGH, Localization.Get("Preview.QualityHigh"))
        ];
        SelectedQuality = QualityChoices.Single(choice => choice.Id == quality);
        QualityLabel = Localization.Get("Preview.Quality");
    }

    internal bool BeginCanvasGesture() => session.BeginCanvasGesture();
    internal void CancelCanvasGesture() => session.CancelCanvasGesture();
    internal Task CommitCanvasAsync(CanvasLayerEditEventArgs value) => session.CommitCanvasAsync(value);
    internal void ReportRenderingError(Exception error)
    {
        if (session.IsClosing)
        {
            return;
        }

        session.SetDiagnosticError("Video editing preview", error);
        session.ShowError(error, false);
    }
    internal void ReportRenderingRecovery()
    {
        if (!session.IsClosing)
        {
            session.SetDiagnosticError("Video editing preview", null);
        }
    }

    public string FileTitle
    {
        get => fileTitle;
        set => SetProperty(ref fileTitle, value);
    }

    public PreviewTransportTime Time
    {
        get => time;
        set => SetProperty(ref time, value);
    }

    public string PlayLabel
    {
        get => playLabel;
        set => SetProperty(ref playLabel, value);
    }

    public string MuteLabel
    {
        get => muteLabel;
        set => SetProperty(ref muteLabel, value);
    }

    public string VolumeLabel
    {
        get => volumeLabel;
        set => SetProperty(ref volumeLabel, value);
    }

    public bool IsPlaying
    {
        get => isPlaying;
        set => SetProperty(ref isPlaying, value);
    }

    public bool IsLoopPlaybackEnabled
    {
        get => isLoopPlaybackEnabled;
        set
        {
            if (SetProperty(ref isLoopPlaybackEnabled, value))
            {
                session.OnTimelinePlaybackLoopChanged();
            }
        }
    }

    public bool IsCatchingUp
    {
        get => isCatchingUp;
        set => SetProperty(ref isCatchingUp, value);
    }

    public string EmptyLabel
    {
        get => emptyLabel;
        set => SetProperty(ref emptyLabel, value);
    }

    public bool IsOpening
    {
        get => isOpening;
        set => SetProperty(ref isOpening, value);
    }

    public bool CanPlay
    {
        get => canPlay;
        set => SetProperty(ref canPlay, value);
    }

    public bool CanSeek
    {
        get => canSeek;
        set => SetProperty(ref canSeek, value);
    }

    public bool HasFrame
    {
        get => hasFrame;
        set
        {
            if (SetProperty(ref hasFrame, value))
            {
                OnPropertyChanged(nameof(ShowEmptyHint));
            }
        }
    }

    public double Position
    {
        get => position;
        set => SetProperty(ref position, value);
    }

    public double Duration
    {
        get => duration;
        set => SetProperty(ref duration, value);
    }

    public double Volume
    {
        get => volume;
        set => SetProperty(ref volume, value);
    }

    public bool IsMuted
    {
        get => isMuted;
        set => SetProperty(ref isMuted, value);
    }

    public bool IsScrubbing
    {
        get => isScrubbing;
        set => SetProperty(ref isScrubbing, value);
    }

    public ICommand SeekBackwardCommand => session.ViewModel.GetCommand(WorkbenchCommand.SEEK_BACKWARD);
    public ICommand PreviousFrameCommand => session.ViewModel.GetCommand(WorkbenchCommand.PREVIOUS_FRAME);
    public ICommand PlayCommand => session.ViewModel.GetCommand(WorkbenchCommand.PLAY_PAUSE);
    public ICommand NextFrameCommand => session.ViewModel.GetCommand(WorkbenchCommand.NEXT_FRAME);
    public ICommand SeekForwardCommand => session.ViewModel.GetCommand(WorkbenchCommand.SEEK_FORWARD);
    /// <summary>Commit the request for playback positioning relative to the project time.</summary>
    public Task SeekAsync(MediaTime target) => session.SeekProjectTimeAsync(target);
}
