using System.ComponentModel;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.Common;
using System.Windows.Input;
using Avalonia;
using AegiNext.Desktop.Workspace;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using AegiNext.Desktop.Styling;
using Material.Icons.Avalonia;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Windowing;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed partial class TimelinePanelView : UserControl, IWorkbenchPanelView, IWorkbenchFocusCommandTarget
{
    private readonly WorkbenchSession session;
    private readonly TimelinePanelViewModel viewModel;
    private readonly Action<Window, Guid>? focusSubtitleInput;
    private readonly SubtitleTimelineControl timeline;
    private readonly TimelineOverviewControl overview;
    private readonly MenuItem collapseTrackItem;
    private readonly MenuItem visibilityTrackItem;
    private readonly MenuItem trackStyleItem;
    private readonly MenuItem autoTrackStyleItem;
    private readonly MenuItem animationClearItem;
    private readonly MenuItem effectClipCollapseItem;
    private readonly MenuItem contextKeyframeDeleteItem;
    private readonly SubtitleAuditionMenu auditionMenu;
    private readonly ToolbarToggleButton snapButton;
    private readonly ToolbarToggleButton stepButton;
    private readonly ToolbarToggleButton spectrumButton;
    private readonly ToolbarToggleButton waveformButton;
    private TopLevel? scalingHost;
    private IPointer? animationRowCollapsePointer;
    private bool disposed;
    private bool applying;
    private bool releasingTransportSeek;
    internal TimelinePanelView(TimelinePanelViewModel viewModel, WorkbenchSession session,
        Action<Window, Guid>? focusSubtitleInput = null)
    {
        this.session = session;
        this.viewModel = viewModel;
        this.focusSubtitleInput = focusSubtitleInput;
        AvaloniaXamlLoader.Load(this);
        DataContext = viewModel;
        timeline = this.FindControl<SubtitleTimelineControl>("Timeline")!;
        InitializeAssetDrop();
        ApplyTimelineColors();
        timeline.SetAudioAnalysisDisplay(session.Preferences.AudioAnalysis.Display);
        timeline.SetAudioTrackHeights(session.ApplicationContext.AudioTrackHeights.Current);
        timeline.ShowAudioOnSeparateTracks = session.Preferences.AudioAnalysis.ShowAudioOnSeparateTracks;
        timeline.ShowDragOffsetTooltip = session.Preferences.TimelineDragOffsetTooltipEnabled;
        timeline.ShowDragTimestampTooltip = session.Preferences.TimelineDragTimestampTooltipEnabled;
        timeline.ShowTimestampOnClick = session.Preferences.TimelineDragTimestampTooltipOnClick;
        overview = this.FindControl<TimelineOverviewControl>("TimelineMinimap")!;
        snapButton = this.FindControl<ToolbarToggleButton>("TimelineSnapButton")!;
        stepButton = this.FindControl<ToolbarToggleButton>("TimelineStepButton")!;
        spectrumButton = this.FindControl<ToolbarToggleButton>("TimelineSpectrumButton")!;
        waveformButton = this.FindControl<ToolbarToggleButton>("TimelineWaveformButton")!;
        this.FindControl<MaterialIcon>("TimelineSnapIcon")!.Kind = WorkbenchIcon.ResolveKind("Magnet");
        this.FindControl<MaterialIcon>("TimelineSpectrumIcon")!.Kind = WorkbenchIcon.ResolveKind("Spectrum");
        this.FindControl<MaterialIcon>("TimelineWaveformIcon")!.Kind = WorkbenchIcon.ResolveKind("Waveform");
        TrackMenu = new();
        TrackMenu.Items.Add(CreateMenuItem("AddSubtitleTrackMenuItem", "AddTrack", viewModel.AddTrackCommand));
        TrackMenu.Items.Add(CreateMenuItem("RenameSubtitleTrackMenuItem", "RenameTrack", viewModel.RenameTrackCommand));
        TrackMenu.Items.Add(CreateMenuItem("DeleteSubtitleTrackMenuItem", "DeleteTrack", viewModel.DeleteTrackCommand));
        TrackMenu.Items.Add(new Separator());
        TrackMenu.Items.Add(CreateMenuItem("MoveSubtitleTrackUpMenuItem", "MoveTrackUp", viewModel.MoveTrackUpCommand));
        TrackMenu.Items.Add(CreateMenuItem("MoveSubtitleTrackDownMenuItem", "MoveTrackDown", viewModel.MoveTrackDownCommand));
        collapseTrackItem = new() { Name = "CollapseSubtitleTrackMenuItem" };
        collapseTrackItem.Click += (_, _) =>
        {
            if (viewModel.SelectedTrackId is { } id)
            {
                timeline.ToggleTrackCollapse(id);
            }
        };
        TrackMenu.Items.Add(collapseTrackItem);
        visibilityTrackItem = new() { Name = "ToggleTrackVisibilityMenuItem" };
        visibilityTrackItem.Click += async (_, _) =>
        {
            if (viewModel.Document.Tracks.FirstOrDefault(track => track.Id == viewModel.SelectedTrackId) is { } track)
            {
                await viewModel.SetTrackHiddenAsync(track.Id, !track.IsHidden);
            }
        };
        TrackMenu.Items.Add(visibilityTrackItem);
        TrackMenu.Items.Add(new Separator());
        trackStyleItem = CreateMenuItem("SubtitleTrackStyleMenuItem", "TrackSubtitleStyle");
        autoTrackStyleItem = new()
        {
            Name = "AutoApplySubtitleTrackStyleMenuItem", ToggleType = MenuItemToggleType.CheckBox,
            Icon = WorkbenchIcon.Create("TrackStyleAutoApply"),
            Command = viewModel.ToggleTrackAutoStyleCommand
        };
        autoTrackStyleItem.Bind(MenuItem.HeaderProperty, Localization.Observe("Workbench.TrackStyleAutoApply").ToBinding());
        TrackMenu.Items.Add(trackStyleItem);
        TrackMenu.Items.Add(autoTrackStyleItem);
        auditionMenu = new(session, "TimelineClipActionsMenuItem");
        ClipMenu = new();
        ClipMenu.Items.Add(CreateMenuItem("CreateTimelineSubtitleMenuItem", "CreateTimelineSubtitle", viewModel.CreateSubtitleCommand));
        ClipMenu.Items.Add(new Separator());
        ClipMenu.Items.Add(CreateMenuItem("CopyTimelineClipsMenuItem", "CopyTimelineClips", viewModel.CopyClipsCommand));
        ClipMenu.Items.Add(CreateMenuItem("PasteTimelineClipsMenuItem", "PasteTimelineClips", viewModel.PasteClipsCommand));
        ClipMenu.Items.Add(CreateMenuItem("MoveTimelineClipsMenuItem", "Move", viewModel.MoveClipsCommand));
        ClipMenu.Items.Add(new Separator());
        ClipMenu.Items.Add(auditionMenu.Item);
        ClipMenu.Items.Add(changeSpeaker);
        ClipMenu.Items.Add(new Separator());
        ClipMenu.Items.Add(colorTagMenu.Item);
        ClipMenu.Items.Add(CreateMenuItem("ClearClipAnimationTracksMenuItem", "ClearClipAnimationTracks", viewModel.ClearClipAnimationTracksCommand));
        ClipMenu.Items.Add(new Separator());
        ClipMenu.Items.Add(CreateMenuItem("DeleteTimelineClipsMenuItem", "DeleteTimelineClips", viewModel.DeleteClipsCommand));
        AnimationMenu = new();
        contextKeyframeDeleteItem = CreateMenuItem("DeleteTimelineKeyframeMenuItem", "DeleteKeyframe", viewModel.DeleteContextKeyframeCommand);
        AnimationMenu.Items.Add(contextKeyframeDeleteItem);
        animationClearItem = new() { Name = "ClearAnimationPropertyTracksMenuItem", Command = viewModel.ClearEffectClipCommand };
        AnimationMenu.Items.Add(animationClearItem);
        effectClipCollapseItem = new() { Name = "ToggleEffectClipCollapseMenuItem", Command = viewModel.ToggleEffectClipCollapseCommand };
        AnimationMenu.Items.Add(effectClipCollapseItem);
        RefreshAnimationMenu();
        timeline.TrackContextRequested += OnTrackContextRequested;
        timeline.ClipContextRequested += OnClipContextRequested;
        timeline.EffectClipContextRequested += OnEffectClipContextRequested;
        timeline.EffectClipSelected += OnEffectClipSelected;
        timeline.EffectInstanceTimingChanged += OnEffectInstanceTimingChanged;
        timeline.EffectClipReorderCompleted += OnEffectClipReorderCompleted;
        timeline.TrackSoloRequested += OnTrackSoloRequested;
        timeline.TrackVisibilityRequested += OnTrackVisibilityRequested;
        timeline.TrackCollapseRequested += OnTrackCollapseRequested;
        timeline.PlaybackRangeCleared += (_, _) => viewModel.PlaybackRange = null;
        timeline.PlaybackRangeSelected += async range => await session.SetTimelinePlaybackRangeAsync(range);
        timeline.SeekRequested += async (_, e) =>
        {
            if (timeline.IsSeeking && !viewModel.IsSeeking)
            {
                viewModel.IsSeeking = true;
            }
            await viewModel.SeekAsync(e.Time);
        };
        timeline.ClipSelectionChanged += (_, e) => e.SelectionAccepted = viewModel.SelectLayers(e);
        timeline.ClipClicked += (_, _) =>
        {
            if (session.SeekSelectedClipAfterClick() is { } time)
            {
                timeline.ShowClickedTimestamp(time);
            }
        };
        timeline.TrackSelected += (_, e) => e.SelectionAccepted = viewModel.SelectTrack(e.Id);
        timeline.TrackReorderCompleted += async (_, e) => await viewModel.CommitTrackReorderAsync(e);
        timeline.ViewportChanged += OnViewportChanged;
        overview.ViewportChanged += OnViewportChanged;
        timeline.TimingChanged += async (_, e) => await viewModel.CommitTimingAsync(e);
        timeline.ClassicTimingRequested += async (_, e) => await viewModel.CommitClassicTimingAsync(e);
        timeline.ClipsMoveCompleted += async (_, e) => await viewModel.CommitClipsMoveAsync(e);
        timeline.ClipRollCompleted += async (_, e) => await viewModel.CommitClipRollAsync(e);
        timeline.KeyframeSelected += (_, e) => e.SelectionAccepted = viewModel.SelectKeyframe(e);
        timeline.KeyframeMoved += async (_, e) => await viewModel.MoveKeyframeAsync(e);
        timeline.EffectClipCollapseRequested += OnEffectClipCollapseRequested;
        AddHandler(PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPreviewPointerReleased, RoutingStrategies.Tunnel);
        timeline.AddHandler(PointerPressedEvent, (_, _) => viewModel.IsSeeking = timeline.IsSeeking, RoutingStrategies.Bubble, true);
        timeline.AddHandler(PointerReleasedEvent, (_, _) => releasingTransportSeek = timeline.IsSeeking,
            RoutingStrategies.Tunnel, true);
        timeline.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            viewModel.IsSeeking = false;
            releasingTransportSeek = false;
        }, RoutingStrategies.Bubble, true);
        timeline.AddHandler(PointerCaptureLostEvent, (_, _) =>
        {
            if (!releasingTransportSeek && viewModel.IsSeeking)
            {
                session.CancelInteractiveSeeking();
                viewModel.IsSeeking = false;
            }
        }, RoutingStrategies.Bubble, true);
        timeline.SizeChanged += (_, _) =>
        {
            viewModel.RefreshViewport();
        };
        viewModel.PropertyChanged += OnViewModelChanged;
        viewModel.SpeakerReview.PropertyChanged += OnSpeakerReviewChanged;
        session.ViewModel.PropertyChanged += OnSpeakerAvailabilityChanged;
        session.ViewModel.Preview.PropertyChanged += OnSpeakerAvailabilityChanged;
        session.SpeakerPreviewChanged += OnSpeakerPreviewChanged;
        session.SpeakerAnalysisStatusChanged += OnSpeakerAnalysisStatusChanged;
        timeline.SpeakerTurnSelected += OnSpeakerTurnSelected;
        timeline.SpeakerTimingRequested += viewModel.SpeakerReview.RetimePreview;
        timeline.SpeakerMenuRequested += ShowSpeakerMenu;
        session.PreferencesChanged += OnPreferencesChanged;
        session.ApplicationContext.AudioTrackHeights.Changed += OnAudioTrackHeightsChanged;
        timeline.AudioTrackHeightChanged += OnAudioTrackHeightChanged;
        Localization.LanguageChanged += OnLanguageChanged;
        session.StyleLibraryChanged += OnStyleLibraryChanged;
        session.ViewModel.GesturesCancelled += OnGesturesCancelled;
        ApplyState();
        viewModel.SpeakerReview.Refresh();
        RefreshTrackMenu();
        var nameInput = this.FindControl<TextBox>("TimelineTrackNameInput")!;
        nameInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                viewModel.CancelTrackRenameCommand.Execute(null);
                timeline.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && viewModel.ConfirmTrackRenameCommand.CanExecute(null))
            {
                viewModel.ConfirmTrackRenameCommand.Execute(null);
                e.Handled = true;
            }
        };
    }

    public string PanelId => "timeline";
    internal ContextMenu TrackMenu { get; }
    internal ContextMenu ClipMenu { get; }
    internal ContextMenu AnimationMenu { get; }
    public bool CanExecuteFocusCommand(WorkbenchCommand command, IInputElement focusedElement)
    {
        if (!ReferenceEquals(focusedElement, timeline) || TrackMenu.IsOpen || ClipMenu.IsOpen || AnimationMenu.IsOpen || SpeakerMenu.IsOpen)
        {
            return false;
        }
        if (HandlesSpeakerShortcut(command))
        {
            return true;
        }
        return command switch
        {
            WorkbenchCommand.AUDITION_BEFORE_SUBTITLE or WorkbenchCommand.AUDITION_AFTER_SUBTITLE or
                WorkbenchCommand.AUDITION_SUBTITLE_BEGIN or WorkbenchCommand.AUDITION_SUBTITLE_END or
                WorkbenchCommand.AUDITION_SUBTITLE => session.CanAuditionSubtitle && !timeline.HasActiveDrag,
            WorkbenchCommand.ADVANCE_SUBTITLE_ROW => !timeline.HasActiveDrag && viewModel.SelectedEffectClipId is null &&
                session.SelectedKeyTime is null && session.CanAdvanceSelectedSubtitleRow,
            WorkbenchCommand.END_TEXT_INPUT => timeline.HasActiveDrag,
            WorkbenchCommand.COPY_CLIPS => viewModel.CanCopyClips,
            WorkbenchCommand.DELETE_SUBTITLE => viewModel.CanDeleteTimelineSelection,
            WorkbenchCommand.PASTE_CLIPS => !session.IsProjectBusy && timeline.GetClipPasteTarget() is not null &&
                (viewModel.CanPasteClips || TopLevel.GetTopLevel(this)?.Clipboard is not null),
            _ => false
        };
    }

    public bool TryExecuteFocusCommand(WorkbenchCommand command, IInputElement focusedElement)
    {
        if (!CanExecuteFocusCommand(command, focusedElement))
        {
            return false;
        }
        if (HandlesSpeakerShortcut(command))
        {
            RunSpeakerShortcut(command);
            return true;
        }
        switch (command)
        {
            case WorkbenchCommand.AUDITION_BEFORE_SUBTITLE:
            case WorkbenchCommand.AUDITION_AFTER_SUBTITLE:
            case WorkbenchCommand.AUDITION_SUBTITLE_BEGIN:
            case WorkbenchCommand.AUDITION_SUBTITLE_END:
            case WorkbenchCommand.AUDITION_SUBTITLE:
                _ = session.ExecuteCommandAsync(command);
                break;
            case WorkbenchCommand.ADVANCE_SUBTITLE_ROW:
                _ = AdvanceSubtitleRowAsync();
                break;
            case WorkbenchCommand.END_TEXT_INPUT:
                CancelGestures();
                break;
            case WorkbenchCommand.COPY_CLIPS:
                _ = viewModel.CopySelectedClipsAsync();
                break;
            case WorkbenchCommand.PASTE_CLIPS:
                if (!viewModel.CanPasteClips)
                {
                    var placement = timeline.GetClipPasteTarget()!;
                    _ = session.RunCommandAsync(() => session.Assets.PasteAsync(TopLevel.GetTopLevel(this)!.Clipboard!,
                        true, time: placement.Time, trackId: placement.TrackId));
                    break;
                }
                if (timeline.GetClipPasteTarget() is not { } target)
                {
                    return false;
                }
                _ = viewModel.PasteSelectedClipsAsync(target);
                break;
            case WorkbenchCommand.DELETE_SUBTITLE:
                _ = viewModel.DeleteTimelineSelectionAsync();
                break;
        }
        return true;
    }

    private async Task AdvanceSubtitleRowAsync()
    {
        if (session.SelectedCueId is not { } sourceId || TopLevel.GetTopLevel(timeline) is not Window sourceWindow ||
            await session.AdvanceSubtitleRowAsync(sourceId) is not { } targetId || targetId == sourceId ||
            focusSubtitleInput is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!disposed && !session.IsClosing && sourceWindow.IsActive && session.SelectedCueId == targetId &&
                ReferenceEquals(TopLevel.GetTopLevel(timeline), sourceWindow) &&
                ReferenceEquals(sourceWindow.FocusManager.GetFocusedElement(), timeline))
            {
                focusSubtitleInput(sourceWindow, targetId);
            }
        }, DispatcherPriority.Input);
    }

    public void CancelGestures()
    {
        session.CancelInteractiveSeeking();
        releasingTransportSeek = false;
        timeline.CancelGesture();
        overview.CancelGesture();
        viewModel.IsSeeking = false;
    }
    public void FocusInvalidField(string? fieldKey)
    {
        timeline.Focus();
    }
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (disposed || applying)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(viewModel.Position):
                timeline.Position = viewModel.Position;
                overview.Position = viewModel.Position;
                break;
            case nameof(viewModel.PlaybackRange):
                timeline.PlaybackRange = viewModel.PlaybackRange;
                viewModel.SpeakerReview.RefreshAvailability();
                break;
            case nameof(viewModel.TimingPreview):
                timeline.SetTimingPreview(viewModel.TimingPreview);
                overview.SetScene(viewModel.Document, viewModel.Viewport, viewModel.FullDuration, viewModel.Position, viewModel.TimingPreview);
                break;
            case nameof(viewModel.IsSpectrumVisible):
            case nameof(viewModel.IsWaveformVisible):
            case nameof(viewModel.Spectrogram):
            case nameof(viewModel.SpectrogramOverview):
            case nameof(viewModel.Waveform):
            case nameof(viewModel.WaveformOverview):
            case nameof(viewModel.AudioDuration):
                ApplyAudioGraphs();
                break;
            case nameof(viewModel.Viewport):
            case nameof(viewModel.FullDuration):
                applying = true;
                try
                {
                    ApplyViewport();
                }
                finally
                {
                    applying = false;
                }
                break;
            case null:
            case "":
            case nameof(viewModel.Document):
            case nameof(viewModel.TimelineViewState):
            case nameof(viewModel.SoloTrackId):
            case nameof(viewModel.SelectedCueId):
            case nameof(viewModel.SelectedLayer):
            case nameof(viewModel.SelectedLayerIds):
            case nameof(viewModel.SelectedTrackId):
            case nameof(viewModel.SelectedMaskNodeId):
            case nameof(viewModel.EffectTarget):
            case nameof(viewModel.SelectedEffectClipId):
            case nameof(viewModel.MediaDuration):
            case nameof(viewModel.IsKoumoriAvailable):
            case nameof(viewModel.IsKoumoriSnapEnabled):
            case nameof(viewModel.KoumoriBoundaries):
            case nameof(viewModel.KoumoriMaximumSnapMilliseconds):
            case nameof(viewModel.IsSnapEnabled):
            case nameof(viewModel.IsStepEnabled):
            case nameof(viewModel.IsClassicTimingEnabled):
                ApplyState();
                break;
        }
        if (e.PropertyName is nameof(viewModel.Document) or nameof(viewModel.SelectedTrackId))
        {
            RefreshTrackMenu();
        }
        if (e.PropertyName == nameof(viewModel.Document))
        {
            viewModel.SpeakerReview.Refresh();
        }
        else if (e.PropertyName is nameof(viewModel.MediaDuration) or nameof(viewModel.SelectedCueId))
        {
            viewModel.SpeakerReview.RefreshAvailability();
        }
        if (e.PropertyName == nameof(viewModel.IsRenamingTrack) && viewModel.IsRenamingTrack)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!disposed && viewModel.IsRenamingTrack)
                {
                    var input = this.FindControl<TextBox>("TimelineTrackNameInput")!;
                    input.Focus();
                    input.SelectAll();
                }
            });
        }
    }
    private void OnEffectClipCollapseRequested(object? sender, TimelineEffectClipCollapseEventArgs e) =>
        viewModel.SetEffectClipCollapsed(e);

    private void OnEffectClipSelected(object? sender, TimelineEffectClipSelectionEventArgs e) =>
        e.SelectionAccepted = viewModel.SelectEffectClip(e);

    private async void OnEffectInstanceTimingChanged(object? sender, TimelineEffectInstanceTimingEventArgs e) =>
        await viewModel.CommitEffectInstanceTimingAsync(e);

    private async void OnEffectClipReorderCompleted(object? sender, TimelineEffectClipReorderEventArgs e) =>
        await viewModel.CommitEffectClipReorderAsync(e);

    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(animationRowCollapsePointer, e.Pointer))
        {
            animationRowCollapsePointer = null;
        }
        if (ReferenceEquals(e.Source, timeline) && timeline.IsHeaderResizePoint(e.GetPosition(timeline)) &&
            e.GetCurrentPoint(timeline).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (ReferenceEquals(e.Source, timeline) && e.GetCurrentPoint(timeline).Properties.IsLeftButtonPressed &&
            (timeline.TryRequestTrackHeaderButton(e.GetPosition(timeline)) || timeline.TryRequestTrackCollapse(e.GetPosition(timeline)) ||
                timeline.TryRequestEffectClipCollapse(e.GetPosition(timeline))))
        {
            animationRowCollapsePointer = e.Pointer;
            e.Handled = true;
            return;
        }

        if (ReferenceEquals(e.Source, timeline) &&
            TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox { DataContext: SubtitleRow })
        {
            timeline.TryRequestClassicTiming(e, preserveFocus: true);
        }
    }

    private void OnPreviewPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (ReferenceEquals(animationRowCollapsePointer, e.Pointer))
        {
            animationRowCollapsePointer = null;
            e.Handled = true;
        }
    }

    private void ApplyState()
    {
        if (applying || disposed)
        {
            return;
        }

        applying = true;
        try
        {
            timeline.Position = viewModel.Position;
            timeline.PlaybackRange = viewModel.PlaybackRange;
            timeline.EffectTarget = viewModel.EffectTarget;
            timeline.SelectedEffectClipId = viewModel.SelectedEffectClipId;
            timeline.SelectedMaskNodeId = viewModel.SelectedMaskNodeId;
            timeline.IsSnapEnabled = viewModel.IsSnapEnabled;
            timeline.IsKoumoriAvailable = viewModel.IsKoumoriAvailable;
            timeline.IsKoumoriSnapEnabled = viewModel.IsKoumoriSnapEnabled;
            timeline.KoumoriMaximumSnapMilliseconds = viewModel.KoumoriMaximumSnapMilliseconds;
            timeline.KoumoriBoundaries = viewModel.KoumoriBoundaries;
            timeline.IsStepEnabled = viewModel.IsStepEnabled;
            timeline.IsClassicTimingEnabled = viewModel.IsClassicTimingEnabled;
            timeline.SetMediaDuration(viewModel.MediaDuration);
            timeline.SetTimingPreview(viewModel.TimingPreview);
            timeline.SetDocument(viewModel.Document, viewModel.SelectedCueId, viewModel.SelectedLayer,
                viewModel.SelectedLayerIds.Count == 0 && viewModel.SelectedLayer is { } selected ? [selected.Id] : viewModel.SelectedLayerIds,
                viewModel.SelectedTrackId);
            timeline.SoloTrackId = viewModel.SoloTrackId;
            timeline.TimelineViewState = viewModel.TimelineViewState;
            ApplyAudioGraphs();
            ApplyViewport();
        }
        finally
        {
            applying = false;
        }
    }

    private void ApplyAudioGraphs()
    {
        timeline.IsSpectrumVisible = viewModel.IsSpectrumVisible;
        timeline.IsWaveformVisible = viewModel.IsWaveformVisible;
        timeline.SetSpectrogram(viewModel.Spectrogram, viewModel.SpectrogramOverview);
        timeline.SetWaveform(viewModel.Waveform, viewModel.WaveformOverview, viewModel.AudioDuration);
    }

    private void ApplyViewport()
    {
        timeline.SetViewport(viewModel.Viewport, viewModel.FullDuration);
        viewModel.Viewport = timeline.Viewport;
        if (viewModel.ApplyPendingSubtitleCenter())
        {
            timeline.SetViewport(viewModel.Viewport, viewModel.FullDuration);
            viewModel.Viewport = timeline.Viewport;
        }
        overview.SetScene(viewModel.Document, timeline.Viewport, viewModel.FullDuration, viewModel.Position, viewModel.TimingPreview);
    }

    private void OnViewportChanged(object? sender, TimelineViewportEventArgs e)
    {
        if (!applying && e.IsUserInitiated)
        {
            viewModel.SuspendPlaybackFollow();
        }
        if (sender == overview)
        {
            timeline.SetViewport(e.Viewport, viewModel.FullDuration, !applying && e.IsUserInitiated);
        }
        viewModel.Viewport = timeline.Viewport;
    }
    private void OnTrackContextRequested(object? sender, TimelineTrackContextEventArgs e)
    {
        AnimationMenu.Close();
        ClipMenu.Close();
        TrackMenu.Close();
        if (e.TrackId is { } id && !viewModel.SelectTrack(id))
        {
            return;
        }

        RefreshTrackMenu();
        TrackMenu.Open(timeline);
    }

    private void OnTrackSoloRequested(object? sender, TimelineTrackSoloEventArgs e)
    {
        viewModel.ToggleTrackSolo(e.TrackId);
    }

    private async void OnTrackVisibilityRequested(object? sender, TimelineTrackVisibilityEventArgs e) =>
        await viewModel.SetTrackHiddenAsync(e.TrackId, e.IsHidden);

    private void OnTrackCollapseRequested(object? sender, TimelineTrackCollapseEventArgs e) => viewModel.SetTrackCollapsed(e);
    private void OnClipContextRequested(object? sender, TimelineClipContextEventArgs e)
    {
        AnimationMenu.Close();
        TrackMenu.Close();
        ClipMenu.Close();
        viewModel.SetClipContext(e);
        var subtitle = session.DocumentSnapshot.Layers.FirstOrDefault(layer => layer.Id == e.LayerId)?.SubtitleId;
        SubtitleSpeakerMenu.Populate(session, changeSpeaker, subtitle, false);
        auditionMenu.Refresh(e.LayerId);
        RefreshColorTagMenu();
        ClipMenu.Open(timeline);
    }
    private void OnEffectClipContextRequested(object? sender, TimelineEffectClipContextEventArgs e)
    {
        TrackMenu.Close();
        ClipMenu.Close();
        AnimationMenu.Close();
        viewModel.SetEffectClipContext(e);
        RefreshAnimationMenu();
        AnimationMenu.Open(timeline);
    }
    private void RefreshAnimationMenu()
    {
        contextKeyframeDeleteItem.IsVisible = viewModel.HasContextKeyframe;
        var clearKey = viewModel.IsContextEffectInstance ? "EffectInstanceRemove" : "ClearEffectClip";
        animationClearItem.Header = Localization.Get("Workbench." + clearKey);
        animationClearItem.Icon = WorkbenchIcon.Create(clearKey);
        effectClipCollapseItem.IsVisible = !viewModel.IsContextEffectInstance;
        var collapseKey = viewModel.IsContextEffectClipCollapsed ? "ExpandEffectClip" : "CollapseEffectClip";
        effectClipCollapseItem.Header = Localization.Get("Workbench." + collapseKey);
        effectClipCollapseItem.Icon = WorkbenchIcon.Create(collapseKey);
    }
    private void RefreshTrackMenu()
    {
        collapseTrackItem.IsEnabled = viewModel.SelectedTrackId.HasValue;
        var collapseKey = viewModel.SelectedTrackId is { } id && timeline.IsTrackCollapsed(id)
            ? "ExpandTrack" : "CollapseTrack";
        collapseTrackItem.Header = Localization.Get("Workbench." + collapseKey);
        collapseTrackItem.Icon = WorkbenchIcon.Create(collapseKey);
        var track = viewModel.Document.Tracks.FirstOrDefault(track => track.Id == viewModel.SelectedTrackId);
        visibilityTrackItem.IsEnabled = track is not null;
        var visibilityKey = track?.IsHidden == true ? "ShowTrack" : "HideTrack";
        visibilityTrackItem.Header = Localization.Get("Workbench." + visibilityKey);
        visibilityTrackItem.Icon = WorkbenchIcon.Create(visibilityKey);
        RefreshStylePresets();
    }
    private void RefreshStylePresets()
    {
        trackStyleItem.Items.Clear();
        var presets = viewModel.StylePresets;
        trackStyleItem.IsEnabled = viewModel.SelectedTrackId.HasValue && presets.Length > 0;
        var currentTrack = viewModel.Document.Tracks.FirstOrDefault(track => track.Id == viewModel.SelectedTrackId);
        autoTrackStyleItem.IsEnabled = currentTrack is not null;
        autoTrackStyleItem.IsChecked = currentTrack?.AutoApplyStyle == true;
        autoTrackStyleItem.CommandParameter = currentTrack?.Id;
        foreach (var preset in presets)
        {
            if (currentTrack is null)
            {
                break;
            }
            trackStyleItem.Items.Add(new MenuItem
            {
                Header = preset.Name,
                Icon = WorkbenchIcon.Create("ApplyStyle"),
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = currentTrack.StylePresetId == preset.Id,
                Command = viewModel.ApplyTrackStyleCommand,
                CommandParameter = new TrackStylePresetRequest(currentTrack.Id, preset.Id)
            });
        }

        ToolTip.SetTip(trackStyleItem, presets.Length == 0 ? Localization.Get("Workbench.NoStylePresets") : currentTrack?.StylePresetName);
    }
    private void OnStyleLibraryChanged(object? sender, EventArgs e)
    {
        if (!disposed)
        {
            RefreshTrackMenu();
        }
    }
    private void ApplyTimelineColors()
    {
        var preferences = session.Preferences;
        timeline.SetAudioGraphPalette(preferences.AudioGraph, preferences.LightAudioGraph);
        timeline.SetClipPalette(preferences.TimelineClips, preferences.LightTimelineClips);
        timeline.SetGridPalette(preferences.TimelineGrid, preferences.LightTimelineGrid);
    }

    private void OnPreferencesChanged(object? sender, EventArgs e)
    {
        viewModel.SpeakerReview.RefreshAvailability();
        ApplyTimelineColors();
        timeline.SetAudioAnalysisDisplay(session.Preferences.AudioAnalysis.Display);
        timeline.ShowAudioOnSeparateTracks = session.Preferences.AudioAnalysis.ShowAudioOnSeparateTracks;
        timeline.ShowDragOffsetTooltip = session.Preferences.TimelineDragOffsetTooltipEnabled;
        timeline.ShowDragTimestampTooltip = session.Preferences.TimelineDragTimestampTooltipEnabled;
        timeline.ShowTimestampOnClick = session.Preferences.TimelineDragTimestampTooltipOnClick;
        timeline.InvalidateVisual();
    }
    private void OnAudioTrackHeightsChanged(object? sender, EventArgs e) =>
        timeline.SetAudioTrackHeights(session.ApplicationContext.AudioTrackHeights.Current);

    private void OnAudioTrackHeightChanged(object? sender, TimelineAudioTrackHeightChangedEventArgs e) =>
        session.ApplicationContext.AudioTrackHeights.SetHeight(e.Track, e.Height);

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        viewModel.RefreshKoumoriStatus();
        viewModel.SpeakerReview.Refresh();
        RefreshTrackMenu();
        RefreshAnimationMenu();
    }
    private static MenuItem CreateMenuItem(string name, string key, ICommand? command = null)
    {
        var item = new MenuItem { Name = name, Command = command, Icon = WorkbenchIcon.Create(key) };
        item.Bind(MenuItem.HeaderProperty, Localization.Observe("Workbench." + key).ToBinding());
        return item;
    }
    private void OnGesturesCancelled(object? sender, EventArgs e) => CancelGestures();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!disposed)
        {
            scalingHost = TopLevel.GetTopLevel(this);
            if (scalingHost is not null)
            {
                scalingHost.ScalingChanged += OnRenderScalingChanged;
                OnRenderScalingChanged(scalingHost, EventArgs.Empty);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachScalingHost();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnRenderScalingChanged(object? sender, EventArgs e)
    {
        if (scalingHost is { } host && !disposed)
        {
            viewModel.RenderScaling = host.RenderScaling;
            timeline.InvalidateVisual();
        }
    }

    private void DetachScalingHost()
    {
        if (scalingHost is { } host)
        {
            host.ScalingChanged -= OnRenderScalingChanged;
            scalingHost = null;
        }
    }

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            DetachScalingHost();
            viewModel.PropertyChanged -= OnViewModelChanged;
            viewModel.SpeakerReview.PropertyChanged -= OnSpeakerReviewChanged;
            session.ViewModel.PropertyChanged -= OnSpeakerAvailabilityChanged;
            session.ViewModel.Preview.PropertyChanged -= OnSpeakerAvailabilityChanged;
            session.SpeakerPreviewChanged -= OnSpeakerPreviewChanged;
            session.SpeakerAnalysisStatusChanged -= OnSpeakerAnalysisStatusChanged;
            timeline.SpeakerTurnSelected -= OnSpeakerTurnSelected;
            timeline.SpeakerTimingRequested -= viewModel.SpeakerReview.RetimePreview;
            timeline.SpeakerMenuRequested -= ShowSpeakerMenu;
            SpeakerMenu.Close();
            session.PreferencesChanged -= OnPreferencesChanged;
            session.ApplicationContext.AudioTrackHeights.Changed -= OnAudioTrackHeightsChanged;
            timeline.AudioTrackHeightChanged -= OnAudioTrackHeightChanged;
            Localization.LanguageChanged -= OnLanguageChanged;
            session.StyleLibraryChanged -= OnStyleLibraryChanged;
            session.ViewModel.GesturesCancelled -= OnGesturesCancelled;
            timeline.ViewportChanged -= OnViewportChanged;
            overview.ViewportChanged -= OnViewportChanged;
            timeline.TrackContextRequested -= OnTrackContextRequested;
            timeline.ClipContextRequested -= OnClipContextRequested;
            timeline.EffectClipContextRequested -= OnEffectClipContextRequested;
            timeline.EffectClipSelected -= OnEffectClipSelected;
            timeline.EffectInstanceTimingChanged -= OnEffectInstanceTimingChanged;
            timeline.EffectClipReorderCompleted -= OnEffectClipReorderCompleted;
            timeline.TrackSoloRequested -= OnTrackSoloRequested;
            timeline.TrackVisibilityRequested -= OnTrackVisibilityRequested;
            timeline.TrackCollapseRequested -= OnTrackCollapseRequested;
            timeline.EffectClipCollapseRequested -= OnEffectClipCollapseRequested;
            RemoveHandler(PointerPressedEvent, OnPreviewPointerPressed);
            RemoveHandler(PointerReleasedEvent, OnPreviewPointerReleased);
            animationRowCollapsePointer = null;
            TrackMenu.Close();
            ClipMenu.Close();
            auditionMenu.Dispose();
            colorTagMenu.Dispose();
            AnimationMenu.Close();
            overview.CancelGesture();
            overview.Dispose();
            timeline.Dispose();
        }
    }
}
