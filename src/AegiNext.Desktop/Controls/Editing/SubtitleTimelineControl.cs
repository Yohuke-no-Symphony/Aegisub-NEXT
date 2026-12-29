using System.Diagnostics;
using System.Globalization;
using AegiNext.Koumori;
using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Reactive;
using Avalonia.Media;
using Avalonia.Styling;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Styling;
using AegiNext.Media.Analysis;
using Material.Icons;

namespace AegiNext.Desktop.Controls;

/// <summary>The subtitle regions and keyframes on the spectrum diagram can only be committed during the completion of the process.</summary>
public sealed partial class SubtitleTimelineControl : Control, IDisposable
{
    private static readonly TimeSpan clipMoveDelay = TimeSpan.FromMilliseconds(150);
    private static readonly Cursor resizeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Geometry clipMaskBadgeIcon = Geometry.Parse(MaterialIconDataProvider.GetData(WorkbenchIcon.ResolveKind("Mask")));
    private ProjectDocument document = new();
    private ProjectClipIndex clipIndex = new(new());
    private ProjectDocument? timingDragDocument;
    private Dictionary<Guid, ProjectLayer> layersById = [];
    private Dictionary<Guid, SubtitleLine> cuesById = [];
    private Dictionary<Guid, TimelineRow> rowsByLayer = [];
    private Dictionary<TimelineEffectClipId, TimelineEffectClip> effectClipsByTarget = [];
    private readonly Dictionary<Guid, Dictionary<AnimationTrackTarget, AnimationTrack>> trackIndexes = [];
    private readonly Dictionary<(Guid LayerId, AnimationTrackTarget Target), (double Minimum, double Maximum)> valueRanges = [];
    private (AudioGraphPalette Dark, AudioGraphPalette Light) audioPalettes =
        (AudioGraphPalettes.Get(0), AudioGraphPalettes.Get(0, isLight: true));
    private AudioGraphPalette AudioPalette => ActualThemeVariant == ThemeVariant.Dark ? audioPalettes.Dark : audioPalettes.Light;
    private AudioAnalysisDisplayOptions audioAnalysisDisplay = new();
    private TimelineDrawingPalette drawingPalette = new(false);
    private IBrush waveformBrush = new SolidColorBrush(AudioGraphColorRamp.Parse(new AudioGraphPalette().Waveform));
    private Guid? selectedCue;
    private Guid? selectedTrack;
    private ProjectLayer? selectedLayer;
    private MediaTime position;
    private TimelineViewport viewport = new();
    private readonly HashSet<Guid> selectedIds = [];
    private IReadOnlyList<MediaTime> snapBoundaries = [];
    private MediaTime? snapTarget;
    private bool deferAutoSeek;
    private ProjectLayer? rollPartner;
    private bool clickPending;
    private bool consumeTrimAlt;
    private IDisposable? trimAltKeyDownSubscription;
    private IDisposable? trimAltKeyUpSubscription;
    private long? clipMovePressedAt;
    private AnimationValue originalAnimationValue;
    private TimelineComponentMask dragComponents;
    private IReadOnlyList<TimelineKeyframeMarker> markers = [];
    private bool markersDirty = true;
    private TimelineHoverState? hover;
    private Guid? hoveredMaskClipId;
    private TimelineEffectClipId? hoveredEffectClipId;
    private List<TimelineRow> rows = [];
    private double duration = 60;
    private Guid? pendingTrackId;
    private Guid? originalTrackId;
    private bool validDrop = true;
    private double subtitleTracksHeight;
    private TimelineDragMode dragMode;
    private Guid dragId;
    private double dragPointer;
    private MediaTime originalStart;
    private MediaTime originalEnd;
    private MediaTime pendingStart;
    private MediaTime pendingEnd;
    private MediaTime originalKey;
    private MediaTime pendingKey;
    private AnimationTrackTarget dragTarget;
    private Guid? dragOperationId;
    private bool dragOperationStart;
    private bool stretching;
    private AnimationTrackTarget effectTarget = new(AnimationProperty.OPACITY);
    private Guid? selectedMaskNodeId;
    private IPointer? capturedPointer;
    private MediaTime? lastSeekRequest;

    /// <summary>Create an interactive timeline.</summary>
    public SubtitleTimelineControl()
    {
        playheadOverlay = new(DrawPlayhead);
        interactionOverlay = new(DrawInteractionOverlay);
        VisualChildren.Add(playheadOverlay);
        VisualChildren.Add(interactionOverlay);
        InitializeTrackReorder();
        viewportCacheTimer.Tick += OnViewportDrawingSettled;
        Focusable = true;
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => RefreshTheme();
        RefreshTheme();
        SizeChanged += (_, _) => RefreshMetrics();
        ResourcesChanged += (_, _) =>
        {
            ReleaseTextLayouts();
            trackHeaderDrawing.Dispose();
            InvalidateSceneDrawing();
            interactionOverlay.InvalidateVisual();
            InvalidateVisual();
        };
        AddHandler(PointerTouchPadGestureMagnifyEvent, OnMagnify);
    }

    public event EventHandler<TimelineSeekEventArgs>? SeekRequested;
    public event EventHandler<TimelineSelectionEventArgs>? CueSelected;
    public event EventHandler<TimelineSelectionEventArgs>? LayerSelected;
    public event EventHandler<TimelineTimingEventArgs>? TimingChanged;
    public event EventHandler<TimelineClipsMoveEventArgs>? ClipsMoveCompleted;
    public event EventHandler<TimelineClipRollEventArgs>? ClipRollCompleted;
    public event EventHandler<TimelineClipContextEventArgs>? ClipContextRequested;
    public event EventHandler<TimelineKeyframeEventArgs>? KeyframeMoved;
    public event EventHandler<TimelineKeyframeEventArgs>? KeyframeSelected;
    public event EventHandler<TimelineSelectionEventArgs>? ClipSelectionChanged;
    /// <summary>When clicking on a clip, there is no drag-and-drop action. The caller can then proceed with the automatic redirection.</summary>
    public event EventHandler? ClipClicked;
    public event EventHandler<TimelineSelectionEventArgs>? TrackSelected;
    public event EventHandler<TimelineTrackContextEventArgs>? TrackContextRequested;
    public event EventHandler<TimelineViewportEventArgs>? ViewportChanged;

    public new AnimationProperty EffectProperty
    {
        get => EffectTarget.Property;
        set => EffectTarget = new(value);
    }

    public AnimationTrackTarget EffectTarget
    {
        get => effectTarget;
        set
        {
            if (effectTarget != value)
            {
                CancelDrag();
                effectTarget = value;
                InvalidateSceneDrawing();
                InvalidateVisual();
            }
        }
    }

    public Guid? SelectedMaskNodeId
    {
        get => selectedMaskNodeId;
        set
        {
            if (selectedMaskNodeId != value)
            {
                selectedMaskNodeId = value;
                InvalidateSceneDrawing();
                InvalidateVisual();
            }
        }
    }

    internal bool HasActiveDrag => dragMode != TimelineDragMode.NONE;
    internal bool IsSeeking => dragMode == TimelineDragMode.SEEK;
    public bool IsSnapEnabled { get; set; } = true;
    public bool IsStepEnabled { get; set; }

    public static readonly StyledProperty<bool> IsSpectrumVisibleProperty =
        AvaloniaProperty.Register<SubtitleTimelineControl, bool>(nameof(IsSpectrumVisible), true);
    public static readonly StyledProperty<bool> IsWaveformVisibleProperty =
        AvaloniaProperty.Register<SubtitleTimelineControl, bool>(nameof(IsWaveformVisible), true);

    static SubtitleTimelineControl()
    {
        AffectsRender<SubtitleTimelineControl>(IsSpectrumVisibleProperty, IsWaveformVisibleProperty);
    }

    public bool IsSpectrumVisible
    {
        get => GetValue(IsSpectrumVisibleProperty);
        set => SetValue(IsSpectrumVisibleProperty, value);
    }

    public bool IsWaveformVisible
    {
        get => GetValue(IsWaveformVisibleProperty);
        set => SetValue(IsWaveformVisibleProperty, value);
    }

    internal MediaTime? SnapTarget => snapTarget;

    public MediaTime Position
    {
        get => position;
        set
        {
            if (position == value || IsSeeking)
            {
                return;
            }

            position = value;
            playheadOverlay.InvalidateVisual();
        }
    }

    public double ViewStart
    {
        get => viewport.StartSeconds;
        set => SetViewport(viewport with { StartSeconds = value }, duration);
    }

    public double PixelsPerSecond
    {
        get => viewport.PixelsPerSecond;
        set => SetViewport(viewport with { PixelsPerSecond = value }, duration);
    }

    public double VisibleDuration => viewport.VisibleDuration;
    public TimelineViewport Viewport => viewport;
    internal double RulerHeight => Math.Min(24, Bounds.Height * 0.2);
    internal double ContentHeight => AudioTracksHeight + SpeakerRowsHeight + subtitleTracksHeight;

    /// <summary>Receive the same editing viewport and project scope; delay the creation of the drawing cache during user navigation, without operating the playback controller.</summary>
    public void SetViewport(TimelineViewport value, double totalDuration, bool isUserInitiated = false)
    {
        duration = Math.Max(0.001, totalDuration);
        var next = value.Resize(Math.Max(0, Bounds.Width - HeaderWidth),
            Math.Max(0, Bounds.Height - RulerHeight), duration, ContentHeight);
        if (next != viewport)
        {
            if (isUserInitiated && VisualRoot is not null)
            {
                DeferViewportDrawingCache();
            }
            viewport = next;
            InvalidateSceneDrawing();
            markersDirty = true;
            ClearHover();
            playheadOverlay.InvalidateVisual();
            interactionOverlay.InvalidateVisual();
            InvalidateVisual();
        }
    }

    /// <summary>Replace the displayed snapshot without holding the variable editor.</summary>
    public void SetDocument(ProjectDocument value, Guid? cueId, ProjectLayer? layer, IReadOnlyList<Guid>? selection = null,
        Guid? trackId = null)
    {
        var nextSelection = selection ?? (layer is null ? Array.Empty<Guid>() : [layer.Id]);
        if (ReferenceEquals(document, value) && selectedCue == cueId && ReferenceEquals(selectedLayer, layer) &&
            selectedIds.SetEquals(nextSelection) && selectedTrack == trackId)
        {
            return;
        }

        var selectionChanged = selectedLayer?.Id != layer?.Id || selectedTrack != trackId;
        var previousProperties = selectedLayer is { } previousLayer ? GetAnimationProperties(previousLayer.Id) : [];
        if (!ReferenceEquals(document, value) || selectedCue != cueId || selectedLayer?.Id != layer?.Id ||
            !selectedIds.SetEquals(nextSelection) || selectedTrack != trackId)
        {
            CancelDrag();
        }

        var documentChanged = !ReferenceEquals(document, value);
        document = value;
        ValidateTrackSoloDocument(value);
        if (documentChanged)
        {
            ReleaseTextLayouts();
            clipIndex = new(value);
            layersById = value.Layers.ToDictionary(item => item.Id);
            cuesById = value.Subtitles.ToDictionary(item => item.Id);
            subtitleLayersByCue = layersById.Values.Where(item => item.SubtitleId.HasValue)
                .ToDictionary(item => item.SubtitleId!.Value);
            RefreshColorTagAppearance();
            valueRanges.Clear();
            trackIndexes.Clear();
        }
        selectedCue = cueId;
        selectedLayer = layer;
        selectedTrack = trackId;
        selectedIds.Clear();
        selectedIds.UnionWith(nextSelection);
        if (documentChanged)
        {
            RebuildRows();
        }
        InvalidateSceneDrawing();
        var animationRowsChanged = selectedLayer is { } nextLayer &&
            !previousProperties.SequenceEqual(GetAnimationProperties(nextLayer.Id));
        if (selectionChanged || animationRowsChanged)
        {
            EnsureSelectedRowVisible();
        }
        else
        {
            SetViewport(viewport, duration);
        }
        InvalidateVisual();
    }

    /// <summary>Apply dark and light audio colors without reanalyzing media or moving the viewport. A single preset retains its automatic light variant.</summary>
    public void SetAudioGraphPalette(AudioGraphPalette value, AudioGraphPalette? light = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        light ??= AudioGraphPalettes.Resolve(value, true);
        if (audioPalettes == (value, light))
        {
            return;
        }

        value.Validate();
        light.Validate();
        var previous = AudioPalette;
        audioPalettes = (value, light);
        if (AudioPalette != previous)
        {
            RefreshAudioGraph();
        }
    }

    /// <summary>Update the display gains and energy maps for cached data, while retaining the timeline and analysis data.</summary>
    public void SetAudioAnalysisDisplay(AudioAnalysisDisplayOptions value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        if (audioAnalysisDisplay == value)
        {
            return;
        }

        var spectrumChanged = !audioAnalysisDisplay.SpectrumBrightness.Equals(value.SpectrumBrightness) ||
            !audioAnalysisDisplay.SpectrumContrast.Equals(value.SpectrumContrast);
        waveformGeometryDirty |= !audioAnalysisDisplay.WaveformGain.Equals(value.WaveformGain);
        audioAnalysisDisplay = value;
        if (spectrumChanged)
        {
            RefreshSpectrumColors();
            UpdateSpectrumBitmaps();
        }
        audioDrawing.Dispose();
        InvalidateVisual();
    }

    private void RefreshTheme()
    {
        ReleaseTextLayouts();
        trackHeaderDrawing.Dispose();
        drawingPalette = new(ActualThemeVariant == ThemeVariant.Dark);
        gridPens = CreateGridPens(GridPalette);
        RefreshClipAppearance();
        RefreshAudioGraph();
        playheadOverlay.InvalidateVisual();
        interactionOverlay.InvalidateVisual();
    }

    private void RefreshAudioGraph()
    {
        RefreshSpectrumColors();
        waveformBrush = new SolidColorBrush(AudioGraphColorRamp.Parse(AudioPalette.Waveform));
        UpdateSpectrumBitmaps();
        InvalidateSceneDrawing();
        InvalidateVisual();
    }

    private void RefreshSpectrumColors()
    {
        var ramp = AudioGraphColorRamp.Create(AudioPalette);
        var colors = new uint[ramp.Length];
        for (var index = 0; index < ramp.Length; index++)
        {
            var level = Math.Pow(index / (double)(ramp.Length - 1), audioAnalysisDisplay.SpectrumContrast) *
                audioAnalysisDisplay.SpectrumBrightness;
            var mapped = (int)Math.Round(Math.Clamp(level, 0, 1) * (ramp.Length - 1));
            var color = ramp[mapped];
            colors[index] = 0xff000000u | (uint)color.R << 16 | (uint)color.G << 8 | color.B;
        }
        if (!colors.AsSpan().SequenceEqual(spectrumColors))
        {
            spectrumColors = colors;
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        playheadOverlay.Measure(availableSize);
        interactionOverlay.Measure(availableSize);
        return default;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var area = new Rect(finalSize);
        playheadOverlay.Arrange(area);
        interactionOverlay.Arrange(area);
        return finalSize;
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        RenderCachedTimeline(context);
    }

    private void DrawSnapIndicator(DrawingContext context)
    {
        if (!HasActiveDrag || !validDrop || snapTarget is not { } target)
        {
            return;
        }

        var x = X(Seconds(target));
        if (x < HeaderWidth || x > Bounds.Width)
        {
            return;
        }

        using var body = context.PushClip(BodyRectangle());
        context.DrawRectangle(drawingPalette.SnapFill, drawingPalette.SnapBorder,
            new(x - 2, RulerHeight + 1, 4, Math.Max(0, Bounds.Height - RulerHeight - 2)));
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        ClearClickedTimestamp();
        clipPastePointer = e.GetPosition(this);
        if (TryBeginAudioTrackResize(e) || TryBeginHeaderResize(e) || TrySelectSpeakerTurn(e))
        {
            return;
        }
        if (TryBeginPlaybackRange(e) || TryRequestClassicTiming(e))
        {
            return;
        }

        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            CancelDrag();
            Focus();
            var contextPoint = e.GetPosition(this);
            if (IsAudioTrackAt(contextPoint.Y))
            {
                e.Handled = true;
                return;
            }
            if (contextPoint.X < HeaderWidth)
            {
                TrackContextRequested?.Invoke(this, new(RowAt(contextPoint.Y)?.TrackId));
            }
            else if (!TryRequestEffectClipContext(contextPoint))
            {
                RequestClipContext(contextPoint, e.KeyModifiers);
            }
            e.Handled = true;
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(this);
        var row = RowAt(point.Y);
        if (TryRequestTrackHeaderButton(point) || TryRequestTrackCollapse(point))
        {
            e.Handled = true;
            return;
        }
        if (TryRequestEffectClipCollapse(point))
        {
            e.Handled = true;
            return;
        }

        Focus();
        if (point.X < HeaderWidth)
        {
            if (row is not null)
            {
                CancelDrag();
                var selection = new TimelineSelectionEventArgs(row.TrackId);
                TrackSelected?.Invoke(this, selection);
                if (selection.SelectionAccepted)
                {
                    BeginTrackReorder(row.TrackId, point, e.Pointer);
                }

                InvalidateVisual();
                e.Handled = true;
            }

            return;
        }

        dragPointer = point.X;
        stretching = (e.KeyModifiers & KeyModifiers.Control) != 0;
        if (row is not null && FindKeyframe(point) is { } hit)
        {
            var selection = new TimelineKeyframeEventArgs(hit.Identity.LayerId, hit.Identity.Target, hit.Identity.Time,
                hit.Identity.Time, components: hit.Components) { OperationId = hit.Identity.OperationId, IsOperationStart = hit.Identity.IsOperationStart };
            KeyframeSelected?.Invoke(this, selection);
            if (!selection.SelectionAccepted)
            {
                e.Handled = true;
                return;
            }

            var currentLayer = layersById[hit.Identity.LayerId];
            var currentTrack = currentLayer.Tracks.Single(item => item.Target == hit.Identity.Target);
            var currentKey = hit.Identity.OperationId is null ? currentTrack.Keyframes.Single(item => item.Time == hit.Identity.Time) :
                new Keyframe(hit.Identity.Time, hit.Value);
            BeginKeyframeDrag(currentLayer, currentKey, point.X, hit.Identity.Target, hit.Components);
            dragOperationId = hit.Identity.OperationId;
            dragOperationStart = hit.Identity.IsOperationStart;
            hover = new(point, hit);
            interactionOverlay.InvalidateVisual();
            if (HasActiveDrag)
            {
                capturedPointer = e.Pointer;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
            return;
        }

        if (TrySelectEffectClip(point, e.Pointer))
        {
            e.Handled = true;
            return;
        }

        if (row is not null)
        {
            foreach (var clip in row.Clips.Reverse())
            {
                var rectangle = ClipRectangle(clip, row);
                if (!rectangle.Contains(point))
                {
                    continue;
                }

                var mode = point.X - rectangle.Left < 8 ? TimelineDragMode.TRIM_START :
                    rectangle.Right - point.X < 8 ? TimelineDragMode.TRIM_END : TimelineDragMode.MOVE;
                var initialDocument = document;
                deferAutoSeek = true;
                bool accepted;
                try
                {
                    accepted = SelectClip(clip, e.KeyModifiers);
                }
                finally
                {
                    deferAutoSeek = false;
                }
                if (!accepted || !ReferenceEquals(initialDocument, document) ||
                    mode == TimelineDragMode.MOVE && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Shift)) != 0)
                {
                    if (accepted)
                    {
                        ClipClicked?.Invoke(this, EventArgs.Empty);
                    }
                    e.Handled = true;
                    return;
                }

                BeginTimingDrag(clip.Id, clip.Start, clip.End, mode, point.X, stretching);
                ObserveTrimAlt(e.KeyModifiers);
                rollPartner = FindRollPartner(clip, mode);
                if (rollPartner is not null)
                {
                    // The adjacent clip moves with the rolling edit. Its edges, including the original shared boundary, are excluded from snapping.
                    CacheSnapBoundaries(clip.Id, rollPartner.Id);
                }
                clickPending = true;
                originalTrackId = pendingTrackId = clip.TrackId;
                capturedPointer = e.Pointer;
                e.Pointer.Capture(this);
                BeginDragTimestamp(point);
                UpdateCursor(point);
                e.Handled = true;
                return;
            }
        }

        ClearPlaybackRange();
        if (point.Y >= RulerHeight && !IsAudioTrackAt(point.Y))
        {
            lastSeekRequest = null;
            var time = TimeAt(point.X, e.KeyModifiers);
            RequestSeek(time);
            ShowClickedTimestamp(time);
            e.Handled = true;
            return;
        }

        dragMode = TimelineDragMode.SEEK;
        lastSeekRequest = null;
        RequestSeek(TimeAt(point.X, e.KeyModifiers));
        if (HasActiveDrag)
        {
            capturedPointer = e.Pointer;
            e.Pointer.Capture(this);
            BeginDragTimestamp(point);
        }

        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (HasActiveDrag)
        {
            return;
        }

        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            if (!TryResizeAudioTrackWithWheel(e))
            {
                Zoom(Math.Exp(Math.Clamp(e.Delta.Y, -20, 20) * 0.12), e.GetPosition(this).X);
            }
        }
        else
        {
            var horizontal = -e.Delta.X * 48;
            var vertical = -e.Delta.Y * 36;
            if ((e.KeyModifiers & KeyModifiers.Shift) != 0)
            {
                horizontal += -e.Delta.Y * 48;
                vertical = 0;
            }

            PublishViewport(viewport.Pan(horizontal, vertical, duration, ContentHeight));
        }

        e.Handled = true;
    }

    private void OnMagnify(object? sender, PointerDeltaEventArgs e)
    {
        if (!HasActiveDrag)
        {
            Zoom(Math.Exp(Math.Clamp(e.Delta.X, -2, 2)), e.GetPosition(this).X);
            e.Handled = true;
        }
    }

    private void Zoom(double factor, double pointerX)
    {
        PublishViewport(viewport.ZoomAt(factor, pointerX - HeaderWidth, duration, ContentHeight));
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        clipPastePointer = point;
        if (dragMode == TimelineDragMode.SPEAKER)
        {
            if (e.Pointer == capturedPointer)
            {
                UpdateSpeakerDrag(point, e.KeyModifiers);
            }
            e.Handled = true;
            return;
        }
        if (dragMode == TimelineDragMode.PLAYBACK_RANGE)
        {
            if (e.Pointer == capturedPointer)
            {
                UpdatePlaybackRange(point, e.KeyModifiers);
            }
            e.Handled = true;
            return;
        }
        if (dragMode == TimelineDragMode.AUDIO_TRACK_RESIZE)
        {
            if (e.Pointer == capturedPointer)
            {
                UpdateAudioTrackResize(point.Y);
            }
            e.Handled = true;
            return;
        }
        if (dragMode == TimelineDragMode.HEADER_RESIZE)
        {
            if (e.Pointer == capturedPointer)
            {
                UpdateHeaderResize(point.X);
            }
            e.Handled = true;
            return;
        }
        ObserveTrimAlt(e.KeyModifiers);
        if (clipMovePressedAt is { } pressedAt)
        {
            if (Stopwatch.GetElapsedTime(pressedAt) < clipMoveDelay)
            {
                e.Handled = true;
                return;
            }
            clipMovePressedAt = null;
        }
        var seconds = (point.X - dragPointer) / PixelsPerSecond;
        var delta = IsStepEnabled && (e.KeyModifiers & KeyModifiers.Alt) == 0
            ? new MediaTime((long)Math.Round(seconds * 1000000), 1000000)
            : TimeFromSeconds(seconds, e.KeyModifiers);
        var clipDelta = ClipDeltaFromSeconds(seconds, e.KeyModifiers);
        var minimum = new MediaTime(1, 1000);
        snapTarget = null;
        switch (dragMode)
        {
            case TimelineDragMode.EFFECT_MOVE:
            case TimelineDragMode.EFFECT_TRIM_START:
            case TimelineDragMode.EFFECT_TRIM_END:
                UpdateEffectInstanceDrag(clipDelta, e.KeyModifiers);
                break;
            case TimelineDragMode.TRACK_REORDER:
                UpdateTrackReorder(point);
                break;
            case TimelineDragMode.EFFECT_REORDER:
                UpdateEffectReorder(point, e.KeyModifiers);
                break;
            case TimelineDragMode.SEEK:
                RequestSeek(TimeAt(point.X, e.KeyModifiers));
                break;
            case TimelineDragMode.MOVE:
                UpdateMove(clipDelta, e.KeyModifiers);
                break;
            case TimelineDragMode.TRIM_START:
                pendingStart = Max(rollPartner?.Start + minimum ?? MediaTime.Zero, Min(originalEnd - minimum,
                    SnapSubtitleEdge(originalStart + clipDelta, e.KeyModifiers, KoumoriBoundaryKind.Start)));
                snapTarget = snapTarget == pendingStart ? snapTarget : null;
                break;
            case TimelineDragMode.TRIM_END:
                pendingEnd = Max(originalStart + minimum, SnapSubtitleEdge(originalEnd + clipDelta, e.KeyModifiers, KoumoriBoundaryKind.End));
                if (rollPartner is not null)
                {
                    pendingEnd = Min(rollPartner.End - minimum, pendingEnd);
                }
                snapTarget = snapTarget == pendingEnd ? snapTarget : null;
                break;
            case TimelineDragMode.KEYFRAME:
                var keyLayer = layersById[dragId];
                var sceneTime = keyLayer.Start + originalKey - keyLayer.AnimationOffset + delta;
                pendingKey = LayerAnimationTiming.ClampTime(keyLayer,
                    SnapEdit(sceneTime, e.KeyModifiers) - keyLayer.Start + keyLayer.AnimationOffset);
                snapTarget = snapTarget == keyLayer.Start + pendingKey - keyLayer.AnimationOffset ? snapTarget : null;
                break;
        }

        if (dragMode is TimelineDragMode.MOVE or TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END)
        {
            var previousTrack = pendingTrackId;
            UpdateTimingDrop(point.Y);
            if (!validDrop || snapTarget != pendingStart && snapTarget != pendingEnd)
            {
                snapTarget = null;
            }
            if (previousTrack != pendingTrackId)
            {
                RebuildRows();
            }
        }

        if (dragMode is not (TimelineDragMode.NONE or TimelineDragMode.SEEK))
        {
            InvalidateVisual();
        }

        if (dragMode is not (TimelineDragMode.NONE or TimelineDragMode.SEEK or TimelineDragMode.TRACK_REORDER or TimelineDragMode.EFFECT_REORDER))
        {
            InvalidateSceneDrawing();
        }
        UpdateDragOffset(point);
        if (e.Pointer == capturedPointer)
        {
            ObserveDragTimestampMovement(point);
        }
        UpdateHover(point);
        UpdateTrackButtonHover(point);
        UpdateCursor(point);
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        clipPastePointer = e.GetPosition(this);
        var mode = dragMode;
        if (mode == TimelineDragMode.SPEAKER)
        {
            if (e.Pointer == capturedPointer && e.InitialPressMouseButton == MouseButton.Left)
            {
                UpdateSpeakerDrag(e.GetPosition(this), e.KeyModifiers);
                var edits = speakerDraft;
                CancelDrag();
                if (edits.Count > 0)
                {
                    SpeakerTimingRequested?.Invoke(edits);
                }
                UpdateCursor(e.GetPosition(this));
            }
            e.Handled = true;
            return;
        }
        if (mode == TimelineDragMode.PLAYBACK_RANGE)
        {
            if (e.Pointer == capturedPointer && e.InitialPressMouseButton == MouseButton.Left)
            {
                CompletePlaybackRange(e.GetPosition(this), e.KeyModifiers);
            }
            e.Handled = true;
            return;
        }
        if (mode == TimelineDragMode.AUDIO_TRACK_RESIZE)
        {
            if (e.Pointer == capturedPointer && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                UpdateAudioTrackResize(e.GetPosition(this).Y);
                FinishAudioTrackResize(true);
            }
            e.Handled = true;
            return;
        }
        if (mode == TimelineDragMode.HEADER_RESIZE)
        {
            if (e.Pointer == capturedPointer && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                UpdateHeaderResize(e.GetPosition(this).X);
                FinishHeaderResize(true);
            }
            e.Handled = true;
            return;
        }
        MediaTime? clickedSeekTime = null;
        if (mode == TimelineDragMode.SEEK)
        {
            var point = e.GetPosition(this);
            var time = TimeAt(point.X, e.KeyModifiers);
            if (e.Pointer == capturedPointer && e.InitialPressMouseButton == MouseButton.Left)
            {
                ObserveDragTimestampMovement(point);
                if (!dragTimestampMoved)
                {
                    clickedSeekTime = time;
                }
            }
            RequestSeek(time);
        }

        var trackReorder = mode == TimelineDragMode.TRACK_REORDER ? CompleteTrackReorder(e.GetPosition(this)) : null;
        var effectReorder = mode == TimelineDragMode.EFFECT_REORDER ? CompleteEffectReorder(e.GetPosition(this), e.KeyModifiers) : null;
        var expectedTimingDocument = timingDragDocument;
        var targetTrack = pendingTrackId;
        var canCommit = validDrop;
        var batchMove = IsBatchMove && canCommit && pendingStart != originalStart
            ? new TimelineClipsMoveEventArgs(dragId, movingClips.Keys, pendingStart - originalStart) : null;
        var wasBatchMove = IsBatchMove;
        var clicked = clickPending && validDrop && pendingStart == originalStart && pendingEnd == originalEnd &&
            targetTrack == originalTrackId;
        var roll = rollPartner is { } partner && !clicked && validDrop && mode is TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END
            ? mode == TimelineDragMode.TRIM_END
                ? new TimelineClipRollEventArgs(dragId, partner.Id, pendingEnd, expectedTimingDocument)
                : new TimelineClipRollEventArgs(partner.Id, dragId, pendingStart, expectedTimingDocument)
            : null;
        var effectTiming = CompleteEffectInstanceDrag();
        CancelDrag();
        if (clickedSeekTime is { } clickedTime)
        {
            ShowClickedTimestamp(clickedTime);
        }
        if (clicked)
        {
            ClipClicked?.Invoke(this, EventArgs.Empty);
        }
        if (roll is not null)
        {
            ClipRollCompleted?.Invoke(this, roll);
        }
        else if (effectReorder is not null)
        {
            EffectClipReorderCompleted?.Invoke(this, effectReorder);
        }
        else if (effectTiming is not null)
        {
            EffectInstanceTimingChanged?.Invoke(this, effectTiming);
        }
        else if (trackReorder is not null)
        {
            TrackReorderCompleted?.Invoke(this, trackReorder);
        }
        else if (mode == TimelineDragMode.KEYFRAME && pendingKey != originalKey)
        {
            KeyframeMoved?.Invoke(this, new(dragId, dragTarget, originalKey, pendingKey,
                originalAnimationValue, dragComponents) { OperationId = dragOperationId, IsOperationStart = dragOperationStart });
        }
        else if (batchMove is not null)
        {
            ClipsMoveCompleted?.Invoke(this, batchMove);
        }
        else if (!wasBatchMove && mode is (TimelineDragMode.MOVE or TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END) &&
                 canCommit && (pendingStart != originalStart || pendingEnd != originalEnd || targetTrack != originalTrackId))
        {
            var editedLayer = layersById[dragId];
            TimingChanged?.Invoke(this, new(dragId, originalStart, pendingStart, pendingEnd,
                stretching ? TimelineEditMode.STRETCH : TimelineEditMode.CROP, mode == TimelineDragMode.MOVE)
            {
                SubtitleId = editedLayer.SubtitleId,
                TrackId = targetTrack,
                ExpectedDocument = expectedTimingDocument
            });
        }

        RebuildRows();
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CancelDrag();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ClearClickedTimestamp();
        ResetTrimAlt();
        clipPasteDisposed = true;
        ClearTrackButtonHover();
        DisposeTrackReorder();
        viewportCacheTimer.Stop();
        viewportCacheTimer.Tick -= OnViewportDrawingSettled;
        clipPastePointer = null;
        Localization.LanguageChanged -= OnLanguageChanged;
        CancelDrag();
        DisposeDrawingCaches();
        ReleaseTextLayouts();
        spectrumDisposed = true;
        detailSpectrumLayer.SetSource(null);
        overviewSpectrumLayer.SetSource(null);
        DetachSpectrumDrawing();
        ReleaseWaveformDrawing();
        waveform = null;
        waveformOverview = null;
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachSpectrumDrawing();
        Localization.LanguageChanged += OnLanguageChanged;
        InvalidateSceneDrawing();
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachSpectrumDrawing();
        ResetTrimAlt();
        ClearTrackButtonHover();
        viewportCacheTimer.Stop();
        clipPastePointer = null;
        Localization.LanguageChanged -= OnLanguageChanged;
        CancelGesture();
        DisposeDrawingCaches();
        ReleaseTextLayouts();
        ReleaseWaveformDrawing();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        ReleaseTextLayouts();
        trackHeaderDrawing.Dispose();
        interactionOverlay.InvalidateVisual();
        RefreshTrackButtonTooltip();
        InvalidateSceneDrawing();
        if (hoveredMaskClipId.HasValue)
        {
            ToolTip.SetTip(this, Localization.Get("Workbench.ClipMask"));
        }
        InvalidateVisual();
    }

    private bool CanBypassTrimStep => IsStepEnabled &&
        dragMode is TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END;

    private void ObserveTrimAlt(KeyModifiers modifiers)
    {
        if (CanBypassTrimStep)
        {
            consumeTrimAlt |= (modifiers & KeyModifiers.Alt) != 0;
            trimAltKeyDownSubscription ??= KeyDownEvent.Raised.Subscribe(
                new AnonymousObserver<(object Sender, RoutedEventArgs Args)>(OnTrimAltInput));
            trimAltKeyUpSubscription ??= KeyUpEvent.Raised.Subscribe(
                new AnonymousObserver<(object Sender, RoutedEventArgs Args)>(OnTrimAltInput));
        }
    }

    private void OnTrimAltInput((object Sender, RoutedEventArgs Args) input)
    {
        if (input.Args is not KeyEventArgs { Key: Key.LeftAlt or Key.RightAlt } key ||
            key.Source is not Visual source ||
            !ReferenceEquals(TopLevel.GetTopLevel(source), TopLevel.GetTopLevel(this)))
        {
            return;
        }

        if (key.RoutedEvent == KeyDownEvent && (CanBypassTrimStep || consumeTrimAlt))
        {
            consumeTrimAlt = true;
            key.Handled = true;
        }
        else if (key.RoutedEvent == KeyUpEvent && consumeTrimAlt)
        {
            consumeTrimAlt = false;
            key.Handled = true;
            if (!CanBypassTrimStep)
            {
                ResetTrimAlt();
            }
        }
    }

    private void ResetTrimAlt()
    {
        consumeTrimAlt = false;
        trimAltKeyDownSubscription?.Dispose();
        trimAltKeyDownSubscription = null;
        trimAltKeyUpSubscription?.Dispose();
        trimAltKeyUpSubscription = null;
    }

    internal void BeginTimingDrag(SubtitleLine cue, TimelineDragMode mode, double pointer, bool stretch)
    {
        BeginTimingDrag(cue.Id, cue.Start, cue.End, mode, pointer, stretch);
    }

    private void BeginTimingDrag(Guid id, MediaTime start, MediaTime end, TimelineDragMode mode, double pointer, bool stretch)
    {
        CancelDrag();
        dragMode = mode;
        clipMovePressedAt = mode == TimelineDragMode.MOVE ? Stopwatch.GetTimestamp() : null;
        ObserveTrimAlt(KeyModifiers.None);
        timingDragDocument = document;
        dragId = id;
        dragPointer = pointer;
        stretching = stretch;
        originalStart = pendingStart = start;
        originalEnd = pendingEnd = end;
        validDrop = true;
        FreezeMovingClips(id, mode);
        CacheSnapBoundaries(id);
        FreezeKoumoriBoundaries(id);
    }

    internal void BeginKeyframeDrag(ProjectLayer layer, Keyframe key, double pointer)
    {
        BeginKeyframeDrag(layer, key, pointer, layer.Tracks.First(track => track.Keyframes.Contains(key)).Target);
    }

    private void BeginKeyframeDrag(ProjectLayer layer, Keyframe key, double pointer, AnimationTrackTarget target,
        TimelineComponentMask components = TimelineComponentMask.FIRST)
    {
        CancelDrag();
        dragMode = TimelineDragMode.KEYFRAME;
        dragOperationId = null;
        dragPointer = pointer;
        originalKey = pendingKey = key.Time;
        originalAnimationValue = key.Value;
        dragComponents = components;
        dragId = layer.Id;
        dragTarget = target;
        CacheSnapBoundaries(layer.Id);
    }

    internal void CancelGesture()
    {
        ClearClickedTimestamp();
        ClearHover();
        CancelDrag();
    }

    private void CancelDrag()
    {
        if (dragMode == TimelineDragMode.AUDIO_TRACK_RESIZE)
        {
            FinishAudioTrackResize(false);
            return;
        }
        if (dragMode == TimelineDragMode.HEADER_RESIZE)
        {
            FinishHeaderResize(false);
            return;
        }
        var wasDragging = HasActiveDrag;
        if (dragMode == TimelineDragMode.SPEAKER)
        {
            speakerDraft = [];
            movingTurns = [];
            speakerAnchor = null;
            speakerPartner = null;
        }
        clickPending = false;
        clipMovePressedAt = null;
        rollPartner = null;
        snapTarget = null;
        dragMode = TimelineDragMode.NONE;
        playbackRangeDraft = null;
        ClearDragOffset();
        ClearDragTimestamp();
        interactionOverlay.InvalidateVisual();
        if (!consumeTrimAlt)
        {
            ResetTrimAlt();
        }
        dragEffectClipId = null;
        timingDragDocument = null;
        ClearTrackReorder();
        ClearEffectReorder();
        movingClips.Clear();
        markersDirty = true;
        ClearHover();
        Cursor = null;
        lastSeekRequest = null;
        var pointer = capturedPointer;
        capturedPointer = null;
        pointer?.Capture(null);
        if (wasDragging)
        {
            RebuildRows();
            InvalidateVisual();
        }
    }

    private void RequestSeek(MediaTime target)
    {
        position = target;
        playheadOverlay.InvalidateVisual();
        if (lastSeekRequest != target)
        {
            lastSeekRequest = target;
            interactionOverlay.InvalidateVisual();
            SeekRequested?.Invoke(this, new(target));
        }
    }

    private void DrawEffects(DrawingContext context, ProjectLayer source, ProjectLayer layer, AnimationTrack? track, Rect curve,
        bool isCollapsed)
    {
        var startX = Math.Max(HeaderWidth, X(Seconds(layer.Start)));
        var endX = Math.Min(Bounds.Width, X(Seconds(layer.End)));
        if (endX <= startX)
        {
            return;
        }
        if (track is null)
        {
            return;
        }
        if (isCollapsed)
        {
            context.DrawLine(new Pen(drawingPalette.Foreground, IsSelectedMaskTarget(layer.Id, track.Target) ? 3 : 2),
                new(startX, curve.Center.Y), new(endX, curve.Center.Y));
            return;
        }
        var sharedRange = CachedValueRange(source, track);
        using var clip = context.PushClip(new Rect(startX, curve.Top - 1, endX - startX, curve.Height + 2));
        for (var component = 0; component < (track.InitialValue ?? track.Keyframes[0].Value).ComponentCount; component++)
        {
            var value = (track.InitialValue ?? track.Keyframes[0].Value);
            var area = ComponentCurve(curve, value, component);
            var range = ComponentRange(value, component, sharedRange);
            var curvePen = new Pen(ComponentBrush(value, component), IsSelectedMaskTarget(layer.Id, track.Target) ? 3 : 2);
            if (value.IsColor && component == 3)
            {
                curvePen.DashStyle = DashStyle.Dash;
            }
            Point? previous = null;
            var samples = Math.Max(2, (int)(endX - startX) / 3);
            for (var sample = 0; sample <= samples; sample++)
            {
                var x = startX + sample * (endX - startX) / samples;
                CurveSampleCount++;
                var point = AnimationCurvePoint(layer, track, area, range, component, x);
                if (previous is { } first)
                {
                    context.DrawLine(curvePen, first, point);
                }
                previous = point;
            }
        }
    }

    private void DrawKeyframeMarkers(DrawingContext context, bool previewOnly)
    {
        GetMarkers();
        using var body = context.PushClip(BodyRectangle());
        foreach (var marker in (previewOnly ? previewMarkers : baseMarkers)
                     .OrderBy(marker => IsSelectedMaskTarget(marker.Identity.LayerId, marker.Identity.Target)))
        {
            var diamond = new StreamGeometry();
            var point = marker.Position;
            using (var geometry = diamond.Open())
            {
                geometry.BeginFigure(new(point.X, point.Y - 6));
                geometry.LineTo(new(point.X + 6, point.Y));
                geometry.LineTo(new(point.X, point.Y + 6));
                geometry.LineTo(new(point.X - 6, point.Y));
                geometry.EndFigure(true);
            }
            var brush = IsMultiple(marker.Components) ? new SolidColorBrush(Colors.Gold) :
                ComponentBrush(marker.Value, FirstComponent(marker.Components));
            var border = IsSelectedMaskTarget(marker.Identity.LayerId, marker.Identity.Target)
                ? new Pen(drawingPalette.ActiveClipBorder, 2.5)
                : IsMultiple(marker.Components) ? new Pen(Brushes.White, 1.5) : drawingPalette.MarkerBorder;
            context.DrawGeometry(brush, border, diamond);
        }
    }

    private void DrawHoveredLabel(DrawingContext context, IBrush foreground, bool dark)
    {
        if (hover is null)
        {
            return;
        }
        var marker = FindKeyframe(hover.Pointer);
        hover = hover with { Marker = marker };
        if (marker is null)
        {
            return;
        }
        using var body = context.PushClip(BodyRectangle());
        var text = LabelText(marker);
        var label = LabelRectangle(marker.Position, text);
        context.DrawRectangle(new SolidColorBrush(Color.Parse(dark ? "#F0202C40" : "#F0E7EDF5")),
            new Pen(new SolidColorBrush(Color.Parse(dark ? "#77869E" : "#9AA9BB"))), label, 3, 3);
        DrawText(context, text, label.TopLeft + new Vector(4, 2), foreground, 11);
    }

    internal IReadOnlyList<TimelineKeyframeMarker> KeyframeMarkers => GetMarkers();
    internal TimelineKeyframeMarker? HoveredKeyframe => hover?.Marker;

    private IReadOnlyList<TimelineKeyframeMarker> baseMarkers = [];
    private IReadOnlyList<TimelineKeyframeMarker> previewMarkers = [];
    private TimelineTimingPreview? previewMarkersSnapshot;

    private IReadOnlyList<TimelineKeyframeMarker> GetMarkers()
    {
        var changed = markersDirty;
        if (markersDirty)
        {
            var result = new List<TimelineKeyframeMarker>();
            foreach (var row in rows)
            {
                if (RowY(row) + row.CurveHeight < RulerHeight || RowY(row) > Bounds.Height)
                {
                    continue;
                }
                foreach (var source in VisibleClipsForRow(row))
                {
                    if (source.Id != PreviewLayerId)
                    {
                        AddLayerMarkers(row, source, result);
                    }
                }
            }
            baseMarkers = result;
            markersDirty = false;
        }
        if (previewMarkersSnapshot != timingPreview || changed)
        {
            var result = new List<TimelineKeyframeMarker>();
            if (PreviewLayerId is { } id && rowsByLayer.TryGetValue(id, out var row) &&
                RowY(row) + row.CurveHeight >= RulerHeight && RowY(row) <= Bounds.Height)
            {
                AddLayerMarkers(row, layersById[id], result);
            }
            previewMarkers = result;
            previewMarkersSnapshot = timingPreview;
            changed = true;
        }
        if (changed)
        {
            markers = [.. baseMarkers, .. previewMarkers];
        }
        return markers;
    }

    private void AddLayerMarkers(TimelineRow row, ProjectLayer source, List<TimelineKeyframeMarker> result)
    {
        var layer = DisplayedLayer(source);
        if (X(Seconds(layer.End)) < HeaderWidth - 6 || X(Seconds(layer.Start)) > Bounds.Width + 6)
        {
            return;
        }
        var tracks = TracksFor(layer);
        foreach (var animation in row.Effects.ForLayer(layer.Id))
        {
            if (animation.Id.InstanceId.HasValue)
            {
                continue;
            }
            var target = animation.Id.Target;
            if (CurveRectangle(layer.Id, target) is not { } curve || curve.Bottom < RulerHeight || curve.Top > Bounds.Height)
            {
                continue;
            }
            var track = DisplayedTrack(layer, target, tracks);
            if (track is null)
            {
                continue;
            }
            var range = CachedValueRange(source, track);
            foreach (var operation in track.Transforms)
            {
                foreach (var (time, value, isStart) in new[]
                {
                    (operation.Start, SceneEvaluator.EvaluateTrack(track, operation.Start), true),
                    (operation.End, operation.Value, false)
                })
                {
                    var operationMarkers = CreateMarkers(layer, track.Target, new(time, value), curve, range,
                        animation.IsCollapsed, operation.ComponentMask);
                    result.AddRange(operationMarkers.Select(marker => marker with
                    {
                        Identity = marker.Identity with { OperationId = operation.Id, IsOperationStart = isStart }
                    }));
                }
            }
            foreach (var key in track.Keyframes)
            {
                var x = X(Seconds(layer.Start + key.Time - layer.AnimationOffset));
                if (x >= HeaderWidth - 9 && x <= Bounds.Width + 9)
                {
                    result.AddRange(CreateMarkers(layer, track.Target, key, curve, range, animation.IsCollapsed));
                }
            }
        }
    }

    private List<TimelineKeyframeMarker> CreateMarkers(ProjectLayer layer, AnimationTrackTarget target,
        Keyframe key, Rect curve, (double Minimum, double Maximum) range, bool isCollapsed, int componentMask = 0)
    {
        var x = X(Seconds(layer.Start + key.Time - layer.AnimationOffset));
        var result = new List<TimelineKeyframeMarker>();
        if (x < curve.Left - 0.001 || x > curve.Right + 0.001)
        {
            return result;
        }
        if (isCollapsed)
        {
            var components = (TimelineComponentMask)(componentMask == 0 ? (1 << key.Value.ComponentCount) - 1 : componentMask);
            result.Add(new(new(layer.Id, target, key.Time), key.Value, components, new(x, curve.Center.Y), curve,
                range.Minimum, range.Maximum));
            return result;
        }
        for (var component = 0; component < key.Value.ComponentCount; component++)
        {
            if (componentMask != 0 && (componentMask & (1 << component)) == 0)
            {
                continue;
            }
            var area = ComponentCurve(curve, key.Value, component);
            var limits = ComponentRange(key.Value, component, range);
            var point = new Point(x, ValueY(key.Value.GetComponent(component), limits.Minimum, limits.Maximum, area));
            var mask = ComponentMask(component);
            var index = result.FindIndex(item => item.Curve == area &&
                Enumerable.Range(0, key.Value.ComponentCount).Where(axis => Contains(item.Components, axis))
                    .All(axis => Math.Abs(ValueY(key.Value.GetComponent(axis), limits.Minimum, limits.Maximum, area) - point.Y) <= 1));
            if (index >= 0)
            {
                var previous = result[index];
                var count = CountComponents(previous.Components);
                result[index] = previous with
                {
                    Components = previous.Components | mask,
                    Position = new(x, (previous.Position.Y * count + point.Y) / (count + 1))
                };
            }
            else
            {
                result.Add(new(new(layer.Id, target, key.Time), key.Value, mask, point, area,
                    limits.Minimum, limits.Maximum));
            }
        }
        return result;
    }

    private ProjectLayer DisplayedLayer(ProjectLayer layer)
    {
        layer = ApplyTimingPreview(layer);
        if (dragMode == TimelineDragMode.MOVE && movingClips.ContainsKey(layer.Id))
        {
            var offset = pendingStart - originalStart;
            return layer with { Start = layer.Start + offset, End = layer.End + offset };
        }
        if (rollPartner is { } partner && partner.Id == layer.Id && dragMode is TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END)
        {
            return LayerAnimationTiming.Retime(layer, RollPartnerStart, RollPartnerEnd, TimelineEditMode.CROP);
        }
        if (dragId != layer.Id)
        {
            return layer;
        }
        return dragMode is TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END
            ? LayerAnimationTiming.Retime(layer, pendingStart, pendingEnd,
                stretching ? TimelineEditMode.STRETCH : TimelineEditMode.CROP) : layer;
    }

    private Dictionary<AnimationTrackTarget, AnimationTrack> TracksFor(ProjectLayer layer)
    {
        if (layersById.TryGetValue(layer.Id, out var source) && layer.Tracks != source.Tracks)
        {
            return layer.Tracks.ToDictionary(track => track.Target);
        }
        if (!trackIndexes.TryGetValue(layer.Id, out var tracks))
        {
            tracks = layer.Tracks.ToDictionary(track => track.Target);
            trackIndexes.Add(layer.Id, tracks);
        }
        return tracks;
    }

    private AnimationTrack? DisplayedTrack(ProjectLayer layer, AnimationTrackTarget target,
        Dictionary<AnimationTrackTarget, AnimationTrack> tracks)
    {
        var track = tracks.GetValueOrDefault(target);
        if (track is null || track.Keyframes.IsEmpty && track.Transforms.IsEmpty)
        {
            return null;
        }
        if (dragMode != TimelineDragMode.KEYFRAME || dragId != layer.Id || dragTarget != target)
        {
            return track;
        }
        if (dragOperationId is { } operationId)
        {
            return track with
            {
                Transforms = track.Transforms.Select(operation => operation.Id != operationId ? operation :
                    dragOperationStart ? operation with { Start = pendingKey <= operation.End ? pendingKey : operation.End } :
                    operation with { End = pendingKey >= operation.Start ? pendingKey : operation.Start }).ToImmutableArray()
            };
        }
        return track with
        {
            Keyframes = track.Keyframes.Where(key => key.Time != pendingKey || key.Time == originalKey)
                .Select(key => key.Time == originalKey ? key with { Time = pendingKey } : key)
                .OrderBy(key => key.Time).ToImmutableArray()
        };
    }

    private static TimelineComponentMask ComponentMask(int component) => (TimelineComponentMask)(1 << component);
    private static bool Contains(TimelineComponentMask components, int component) => (components & ComponentMask(component)) != 0;
    private static bool IsMultiple(TimelineComponentMask components) => CountComponents(components) > 1;
    private static int CountComponents(TimelineComponentMask components) => System.Numerics.BitOperations.PopCount((uint)components);
    private static int FirstComponent(TimelineComponentMask components) => System.Numerics.BitOperations.TrailingZeroCount((uint)components);

    private static Rect ComponentCurve(Rect curve, AnimationValue value, int component)
    {
        if (!value.IsColor)
        {
            return curve;
        }
        var alphaHeight = Math.Min(22, Math.Max(8, curve.Height * 0.28));
        return component == 3
            ? new(curve.X, curve.Bottom - alphaHeight, curve.Width, alphaHeight)
            : new(curve.X, curve.Y, curve.Width, Math.Max(1, curve.Height - alphaHeight - 10));
    }

    private static (double Minimum, double Maximum) ComponentRange(AnimationValue value, int component,
        (double Minimum, double Maximum) shared)
    {
        return value.IsColor && component == 3 ? (0, 1) : shared;
    }

    private SolidColorBrush ComponentBrush(AnimationValue value, int component)
    {
        return value.IsColor ? drawingPalette.ColorComponents[component] : drawingPalette.Components[component];
    }

    private static (double Minimum, double Maximum) ValueRange(AnimationTrack track)
    {
        if (track.Property is AnimationProperty.OPACITY or AnimationProperty.FILL_ALPHA
            or AnimationProperty.STROKE_ALPHA or AnimationProperty.PATH_PROGRESS)
        {
            return (0, 1);
        }
        var values = track.Keyframes.Select(frame => frame.Value).Concat(track.Transforms.Select(operation => operation.Value))
            .Concat(track.InitialValue is { } initial ? [initial] : [])
            .SelectMany(value => Enumerable.Range(0, value.IsColor ? 3 : value.ComponentCount).Select(value.GetComponent)).ToArray();
        var minimum = values.Min();
        var maximum = values.Max();
        if ((track.InitialValue ?? track.Keyframes[0].Value).IsColor && minimum >= 0 && maximum <= 1)
        {
            return (0, 1);
        }
        var margin = Math.Max((track.InitialValue ?? track.Keyframes[0].Value).IsColor ? 0.1 : 1, (maximum - minimum) * 0.15);
        if (track.Property is AnimationProperty.BLUR or AnimationProperty.STROKE_WIDTH)
        {
            return (Math.Max(0, minimum - margin),
                Math.Min(track.Property == AnimationProperty.BLUR ? 512 : 4096, maximum + margin));
        }
        return (minimum - margin, maximum + margin);
    }

    private (double Minimum, double Maximum) CachedValueRange(ProjectLayer layer, AnimationTrack track)
    {
        var key = (layer.Id, track.Target);
        if (!valueRanges.TryGetValue(key, out var range))
        {
            range = ValueRange(layer.Tracks.Single(item => item.Target == track.Target));
            valueRanges.Add(key, range);
        }
        return range;
    }

    private Rect LabelRectangle(Point anchor, string text)
    {
        using var formatted = WorkbenchTextFormatting.CreateLayout(this, text, 11, drawingPalette.Foreground);
        var body = BodyRectangle();
        var width = Math.Min(body.Width, formatted.Width + 8);
        var height = Math.Min(body.Height, formatted.Height + 4);
        var left = Math.Clamp(anchor.X + 12, body.Left, Math.Max(body.Left, body.Right - width));
        var top = Math.Clamp(anchor.Y + 6, body.Top, Math.Max(body.Top, body.Bottom - height));
        return new(left, top, width, height);
    }

    private string LabelText(TimelineKeyframeMarker marker)
    {
        var text = string.Join(Environment.NewLine, Enumerable.Range(0, marker.Value.ComponentCount)
            .Where(component => Contains(marker.Components, component))
            .Select(component => AnimationPropertyMetadata.GetComponentName(marker.Identity.Property, component) + " " +
                marker.Value.GetComponent(component).ToString("0.###", CultureInfo.InvariantCulture)));
        if (marker.Identity.Target.NodeId is { } nodeId && layersById.GetValueOrDefault(marker.Identity.LayerId)?.Mask is VectorClipMask vector)
        {
            for (var contourIndex = 0; contourIndex < vector.Contours.Length; contourIndex++)
            {
                var nodes = vector.Contours[contourIndex].Nodes;
                for (var nodeIndex = 0; nodeIndex < nodes.Length; nodeIndex++)
                {
                    if (nodes[nodeIndex].Id == nodeId)
                    {
                        return Localization.Format("Workbench.MaskNodeAnimationRow", AnimationPropertyLocalization.Get(marker.Identity.Property),
                            contourIndex + 1, nodeIndex + 1) + Environment.NewLine + text;
                    }
                }
            }
        }
        return text;
    }

    private Rect BodyRectangle() => new(HeaderWidth, RulerHeight, Math.Max(0, Bounds.Width - HeaderWidth),
        Math.Max(0, Bounds.Height - RulerHeight));

    private void UpdateHover(Point point)
    {
        var maskClip = BodyRectangle().Contains(point) && RowAt(point.Y) is { } row
            ? ClipsForRow(row).Reverse().FirstOrDefault(clip => ClipMaskBadgeRectangle(clip, ClipRectangle(clip, row)) is { } badge && badge.Contains(point))
            : null;
        var effect = maskClip is null ? FindEffectClip(point) : null;
        if (hoveredMaskClipId != maskClip?.Id || hoveredEffectClipId != effect?.Id)
        {
            hoveredMaskClipId = maskClip?.Id;
            hoveredEffectClipId = effect?.Id;
            ToolTip.SetIsOpen(this, false);
            ToolTip.SetTip(this, maskClip is not null ? Localization.Get("Workbench.ClipMask") : effect?.Title);
        }
        var marker = BodyRectangle().Contains(point) ? FindKeyframe(point) : null;
        var next = marker is null ? null : new TimelineHoverState(point, marker);
        var changed = hover?.Marker != marker;
        hover = next;
        if (changed)
        {
            interactionOverlay.InvalidateVisual();
        }
    }

    private void ClearHover()
    {
        if (hoveredMaskClipId.HasValue || hoveredEffectClipId is not null)
        {
            hoveredMaskClipId = null;
            hoveredEffectClipId = null;
            ToolTip.SetIsOpen(this, false);
            ToolTip.SetTip(this, null);
        }
        if (hover is not null)
        {
            hover = null;
            interactionOverlay.InvalidateVisual();
        }
    }

    private static double ValueY(double value, double minimum, double maximum, Rect curve)
    {
        return curve.Top + (1 - (value - minimum) / (maximum - minimum)) * curve.Height;
    }

    internal double ClipTop => selectedLayer is { } layer && GetClipRectangle(layer.Id) is { } rectangle
        ? rectangle.Top : RulerHeight;
    internal double ClipHeight => selectedLayer is { } layer && GetClipRectangle(layer.Id) is { } rectangle
        ? rectangle.Height : 24;
    internal double EffectTop => selectedLayer is { } layer && CurveRectangle(layer.Id, EffectTarget) is { } curve ? curve.Top : RulerHeight;
    internal double EffectHeight => selectedLayer is { } layer && CurveRectangle(layer.Id, EffectTarget) is { } curve ? curve.Height : 1;

    /// <summary>Returns the actual range of clips that were drawn; hidden track clips return null.</summary>
    public Rect? GetClipRectangle(Guid layerId)
    {
        foreach (var row in rows)
        {
            if (ClipsForRow(row).FirstOrDefault(clip => clip.Id == layerId) is { } clip)
            {
                return ClipRectangle(clip, row);
            }
        }

        return null;
    }

    /// <summary>Obtains the visible geometry used for mask marking and hover effects. Returns null if there are no masks or when the viewport is empty.</summary>
    public Rect? GetClipMaskBadgeRectangle(Guid layerId)
    {
        return layersById.GetValueOrDefault(layerId) is { } clip && GetClipRectangle(layerId) is { } rectangle
            ? ClipMaskBadgeRectangle(clip, rectangle) : null;
    }

    private Rect? ClipMaskBadgeRectangle(ProjectLayer clip, Rect rectangle)
    {
        var visible = rectangle.Intersect(BodyRectangle());
        if (clip.Mask is null || visible.Width <= 0 || visible.Height <= 6)
        {
            return null;
        }
        var size = Math.Min(14, visible.Height - 6);
        var left = visible.Left + (visible.Width >= size + 8 ? 4 : 0);
        return new(left, visible.Center.Y - size / 2, Math.Min(size, visible.Width), size);
    }

    /// <summary>Returns the real control coordinates of the keyframes on the expanded property curve.</summary>
    public Point? GetKeyframePoint(Guid layerId, MediaTime time, AnimationValue value)
    {
        return GetKeyframePoint(layerId, EffectTarget, time, value);
    }

    /// <summary>Returns the true coordinates of the keyframes in the specified attribute row.</summary>
    public Point? GetKeyframePoint(Guid layerId, AnimationProperty property, MediaTime time, AnimationValue value,
        int? component = null) => GetKeyframePoint(layerId, new AnimationTrackTarget(property), time, value, component);

    /// <summary>Returns the keyframe coordinates of the complete target row.</summary>
    public Point? GetKeyframePoint(Guid layerId, AnimationTrackTarget target, MediaTime time, AnimationValue value,
        int? component = null)
    {
        var layer = layersById.GetValueOrDefault(layerId);
        var track = layer is null ? null : TracksFor(layer).GetValueOrDefault(target);
        if (layer is null || track is null || CurveRectangle(layerId, target) is not { } curve)
        {
            return null;
        }
        var range = CachedValueRange(layer, track);
        return CreateMarkers(DisplayedLayer(layer), target, new(time, value), curve, range,
                effectClipsByTarget[new(layerId, target)].IsCollapsed)
            .FirstOrDefault(marker => Contains(marker.Components, component ?? 0))?.Position;
    }

    /// <summary>Returns the range of tags currently hovered over by the keyframe; returns null when not hovered over.</summary>
    public Rect? GetKeyframeLabelRectangle(Guid layerId, AnimationProperty property, MediaTime time,
        int? component = null)
    {
        var marker = hover?.Marker;
        return marker?.Identity == new TimelineKeyframeIdentity(layerId, property, time) &&
            Contains(marker.Components, component ?? 0)
            ? LabelRectangle(marker.Position, LabelText(marker)) : null;
    }

    /// <summary>Returns the display order of the clips with existing animation properties.</summary>
    public IReadOnlyList<AnimationProperty> GetAnimationProperties(Guid layerId)
    {
        var row = rowsByLayer.GetValueOrDefault(layerId);
        return row?.Effects.ForLayer(layerId).Select(block => block.Id.Target.Property).Distinct().ToArray() ?? [];
    }

    /// <summary>Return to the complete target of all tracks in the expanded attribute row, preserving the identities of each node and their display order.</summary>
    public IReadOnlyList<AnimationTrackTarget> GetAnimationTargets(Guid layerId)
    {
        var row = rowsByLayer.GetValueOrDefault(layerId);
        return row?.Effects.ForLayer(layerId).Select(block => block.Id.Target).ToArray() ?? [];
    }

    /// <summary>Returns the visible coordinates of the actual track head, for use in panels and accessibility navigation.</summary>
    public Rect? GetTrackHeaderRectangle(Guid trackId)
    {
        return rows.FirstOrDefault(row => row.TrackId == trackId) is { } value
            ? new Rect(0, RowY(value), HeaderWidth, value.Height) : null;
    }

    /// <summary>Obtain the style preset emblem geometry that is shared with the track header drawing; click this area to still select the corresponding track.</summary>
    public Rect? GetTrackStyleBadgeRectangle(Guid trackId)
    {
        return rows.FirstOrDefault(row => row.TrackId == trackId) is { } row
            ? row.StyleBadgeRectangle(TrackHeaderContentY(row), HeaderWidth) : null;
    }

    /// <summary>Achieve a compact display state of the track.</summary>
    public bool IsTrackCollapsed(Guid trackId) => collapsedTrackIds.Contains(trackId);

    /// <summary>Switch to a compact display of the tracks, without modifying the subtitle or animation data.</summary>
    public void ToggleTrackCollapse(Guid trackId)
    {
        if (!document.Tracks.Any(track => track.Id == trackId))
        {
            return;
        }

        RequestTrackCollapse(trackId);
    }

    private Rect? CurveRectangle(Guid layerId, AnimationTrackTarget target)
    {
        var block = effectClipsByTarget.GetValueOrDefault(new(layerId, target));
        if (block is null || GetEffectClipRectangle(block.Id) is not { } rectangle)
        {
            return null;
        }
        return block.IsCollapsed
            ? new Rect(rectangle.X, rectangle.Y + 24, rectangle.Width, 12)
            : new Rect(rectangle.X, rectangle.Y + 20, rectangle.Width, Math.Max(1, rectangle.Height - 34));
    }

    private void RebuildRows()
    {
        var result = new List<TimelineRow>();
        var top = 0d;
        foreach (var track in document.Tracks)
        {
            if (!IsTrackVisible(track.Id))
            {
                continue;
            }
            var clips = clipIndex.GetTrackClips(track.Id);
            var collapsed = collapsedTrackIds.Contains(track.Id);
            var displayedClips = clips.Where(clip => IsBatchMove || dragMode != TimelineDragMode.MOVE ||
                clip.Id != dragId || pendingTrackId == track.Id).ToList();
            if (!IsBatchMove && dragMode == TimelineDragMode.MOVE && originalTrackId.HasValue &&
                pendingTrackId == track.Id && originalTrackId != pendingTrackId)
            {
                displayedClips.Add(layersById[dragId]);
            }
            var effects = collapsed ? TimelineEffectClipLayout.Empty :
                TimelineEffectClipProjection.Create(displayedClips, cuesById, expandedEffectClips);
            var height = (track.StylePresetName is null ? 28 : 48) + effects.Height;
            result.Add(new(track.Id, track.Name, clips, collapsed, top, height, effects,
                track.StylePresetName, track.AutoApplyStyle, track.IsHidden));
            top += height;
        }
        rows = result;
        RefreshTrackButtonTooltip();
        rowClipIndexes = result.ToDictionary(row => row.TrackId, row => new TimelineVisibleClipIndex(row.Clips));
        VisibleClipIndexBuildCount++;
        InvalidateSceneDrawing();
        markersDirty = true;
        ClearHover();
        rowsByLayer = result.SelectMany(row => ClipsForRow(row).Select(clip => (clip.Id, Row: row)))
            .ToDictionary(value => value.Id, value => value.Row);
        effectClipsByTarget = result.SelectMany(row => row.Effects.Layers.Values.SelectMany(blocks => blocks))
            .ToDictionary(block => block.Id);
        subtitleTracksHeight = top;
        interactionOverlay.InvalidateVisual();
    }

    private bool IsSelectedMaskTarget(Guid layerId, AnimationTrackTarget target) => target.NodeId is { } node &&
        layerId == selectedLayer?.Id && node == selectedMaskNodeId;

    private void UpdateCursor(Point point)
    {
        if (dragMode == TimelineDragMode.NONE && AudioTrackGripAt(point).HasValue)
        {
            Cursor = audioTrackResizeCursor;
            return;
        }
        if (dragMode == TimelineDragMode.NONE && IsHeaderResizePoint(point))
        {
            Cursor = resizeCursor;
            return;
        }
        if (UpdateSpeakerCursor(point))
        {
            return;
        }
        if (dragMode == TimelineDragMode.EFFECT_REORDER)
        {
            Cursor = effectReorderHorizontal ? null :
                !effectReorderStarted && effectReorderId?.InstanceId.HasValue == true ? effectMoveCursor : effectReorderCursor;
            return;
        }
        if (IsClassicTimingEnabled && point.X >= HeaderWidth && point.Y >= RulerHeight)
        {
            Cursor = null;
            return;
        }

        if (dragMode is TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END or TimelineDragMode.EFFECT_TRIM_START or TimelineDragMode.EFFECT_TRIM_END)
        {
            Cursor = resizeCursor;
            return;
        }

        if (dragMode != TimelineDragMode.NONE || point.X < HeaderWidth || point.Y < RulerHeight || RowAt(point.Y) is not { } row)
        {
            Cursor = null;
            return;
        }

        if (FindKeyframe(point) is not null || IsEffectClipExpanderPoint(point))
        {
            Cursor = null;
            return;
        }
        if (FindEffectClip(point) is { Id.InstanceId: not null } effect && GetEffectClipRectangle(effect.Id) is { } effectRectangle)
        {
            var edgeWidth = Math.Min(8, effectRectangle.Width / 3);
            Cursor = point.X - effectRectangle.Left < edgeWidth || effectRectangle.Right - point.X < edgeWidth
                ? resizeCursor : effectMoveCursor;
            return;
        }
        if (FindEffectClip(point) is not null)
        {
            Cursor = effectReorderCursor;
            return;
        }
        var clip = row.Clips.Reverse().FirstOrDefault(clip => ClipRectangle(clip, row).Contains(point));
        var rectangle = clip is null ? default : ClipRectangle(clip, row);
        Cursor = clip is not null && (point.X - rectangle.Left < 8 || rectangle.Right - point.X < 8)
            ? resizeCursor : null;
    }

    /// <inheritdoc />
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ClearTrackButtonHover();
        clipPastePointer = null;
        ClearHover();
        if (!HasActiveDrag)
        {
            Cursor = null;
        }
    }

    private IEnumerable<ProjectLayer> ClipsForRow(TimelineRow row)
    {
        var clips = row.Clips.AsEnumerable();
        if (dragMode == TimelineDragMode.MOVE)
        {
            clips = clips.OrderBy(clip => movingClips.ContainsKey(clip.Id));
        }
        foreach (var clip in clips)
        {
            if (IsBatchMove || dragMode != TimelineDragMode.MOVE || clip.Id != dragId || !originalTrackId.HasValue || pendingTrackId == row.TrackId)
            {
                yield return clip;
            }
        }

        if (!IsBatchMove && dragMode == TimelineDragMode.MOVE && originalTrackId.HasValue && pendingTrackId != originalTrackId && row.TrackId == pendingTrackId)
        {
            yield return layersById[dragId];
        }
    }

    private void RefreshMetrics()
    {
        RebuildRows();
        SetViewport(viewport, duration);
        ViewportChanged?.Invoke(this, new(viewport, false));
    }

    private void PublishViewport(TimelineViewport value, bool isUserInitiated = true)
    {
        SetViewport(value, duration, isUserInitiated);
        ViewportChanged?.Invoke(this, new(viewport, isUserInitiated));
    }

    private void EnsureSelectedRowVisible()
    {
        SetViewport(viewport, duration);
        var row = rows.FirstOrDefault(item => item.Clips.Any(clip => clip.Id == selectedLayer?.Id));
        if (row is null)
        {
            return;
        }

        var offset = viewport.VerticalOffset;
        var top = TrackTop(row);
        if (top + row.Height <= offset || top >= offset + viewport.Height)
        {
            offset = top;
        }

        PublishViewport(viewport with { VerticalOffset = offset }, false);
    }

    private double TrackTop(TimelineRow row) => AudioTracksHeight + SpeakerRowsHeight + row.Top;
    private double RowY(TimelineRow row) => RulerHeight + TrackTop(row) - viewport.VerticalOffset;
    private double TrackHeaderContentY(TimelineRow row)
    {
        var top = RowY(row);
        return Bounds.Height - RulerHeight < row.HeaderContentHeight
            ? top : Math.Min(Math.Max(top, RulerHeight), top + row.Height - row.HeaderContentHeight);
    }

    private TimelineRow? RowAt(double y) => y < RulerHeight ? null : rows.FirstOrDefault(row => y >= RowY(row) && y < RowY(row) + row.Height);

    private Rect ClipRectangle(ProjectLayer layer, TimelineRow row)
    {
        layer = ApplyTimingPreview(layer);
        var start = layer.Start;
        var end = layer.End;
        if (dragMode == TimelineDragMode.MOVE && movingClips.ContainsKey(layer.Id))
        {
            start += pendingStart - originalStart;
            end += pendingStart - originalStart;
        }
        else if (dragMode is TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END && dragId == layer.Id)
        {
            start = pendingStart;
            end = pendingEnd;
        }
        else if (dragMode is TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END && rollPartner?.Id == layer.Id)
        {
            start = RollPartnerStart;
            end = RollPartnerEnd;
        }

        return new(X(Seconds(start)), RowY(row) + row.CurveHeight + 2,
            Math.Max(3, Seconds(end - start) * PixelsPerSecond), 24);
    }

    private void UpdateTimingDrop(double pointerY)
    {
        if (IsBatchMove)
        {
            validDrop = BatchDropIsValid();
            return;
        }

        var layer = layersById[dragId];
        validDrop = true;
        if (originalTrackId is not { } sourceTrack)
        {
            return;
        }
        if (rollPartner is not null)
        {
            pendingTrackId = sourceTrack;
            return;
        }

        pendingTrackId = dragMode == TimelineDragMode.MOVE ? RowAt(pointerY)?.TrackId : sourceTrack;
        if (pendingTrackId is not { } targetTrack)
        {
            validDrop = false;
            return;
        }

        var others = clipIndex.GetTrackClips(targetTrack).Where(clip => clip.Id != layer.Id).ToArray();
        if (targetTrack == sourceTrack)
        {
            var before = others.Where(cue => cue.End <= originalStart).Select(cue => cue.End).DefaultIfEmpty(MediaTime.Zero).Max();
            var after = others.Where(cue => cue.Start >= originalEnd).Select(cue => (MediaTime?)cue.Start).Min();
            switch (dragMode)
            {
                case TimelineDragMode.TRIM_START:
                    pendingStart = Max(before, pendingStart);
                    break;
                case TimelineDragMode.TRIM_END:
                    pendingEnd = after is { } boundary ? Min(boundary, pendingEnd) : pendingEnd;
                    break;
            }
        }

        validDrop = !others.Any(cue => pendingStart < cue.End && cue.Start < pendingEnd);
    }

    private MediaTime RollPartnerStart => dragMode == TimelineDragMode.TRIM_END ? pendingEnd : rollPartner!.Start;

    private MediaTime RollPartnerEnd => dragMode == TimelineDragMode.TRIM_START ? pendingStart : rollPartner!.End;

    /// <summary>Select adjacent clips that are on the same track and connect them end to end. Adjust them together when dragging them across the shared boundary.</summary>
    private ProjectLayer? FindRollPartner(ProjectLayer clip, TimelineDragMode mode)
    {
        if (stretching || mode is not (TimelineDragMode.TRIM_START or TimelineDragMode.TRIM_END) || selectedIds.Count < 2)
        {
            return null;
        }

        return layersById.Values.FirstOrDefault(other => other.Id != clip.Id && other.TrackId == clip.TrackId &&
            selectedIds.Contains(other.Id) && (mode == TimelineDragMode.TRIM_END ? other.Start == clip.End : other.End == clip.Start));
    }

    private bool SelectClip(ProjectLayer clip, KeyModifiers modifiers)
    {
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            Toggle(selectedIds, clip.Id);
            if (selectedIds.Count == 0)
            {
                selectedIds.Add(clip.Id);
            }
        }
        else if ((modifiers & KeyModifiers.Shift) != 0 && selectedLayer is { } anchor)
        {
            var order = rows.SelectMany(row => row.Clips).ToArray();
            var first = Array.FindIndex(order, value => value.Id == anchor.Id);
            var last = Array.FindIndex(order, value => value.Id == clip.Id);
            if (first >= 0 && last >= 0)
            {
                selectedIds.Clear();
                selectedIds.UnionWith(order.Skip(Math.Min(first, last)).Take(Math.Abs(last - first) + 1).Select(value => value.Id));
            }
        }
        else if (!selectedIds.Contains(clip.Id))
        {
            selectedIds.Clear();
            selectedIds.Add(clip.Id);
        }

        var primary = selectedIds.Contains(clip.Id) ? clip.Id : selectedIds.First();
        var selection = new TimelineSelectionEventArgs(primary, selectedIds.ToArray()) { DeferAutoSeek = deferAutoSeek };
        ClipSelectionChanged?.Invoke(this, selection);
        if (!selection.SelectionAccepted)
        {
            return false;
        }
        if (clip.SubtitleId is { } cueId)
        {
            CueSelected?.Invoke(this, new(cueId));
        }
        else
        {
            LayerSelected?.Invoke(this, new(primary, selectedIds.ToArray()));
        }
        return true;
    }

    private static void Toggle(HashSet<Guid> values, Guid id)
    {
        if (!values.Remove(id))
        {
            values.Add(id);
        }
    }

    private MediaTime TimeAt(double x, KeyModifiers modifiers) =>
        Max(MediaTime.Zero, TimeFromSeconds(ViewStart + (x - HeaderWidth) / PixelsPerSecond, modifiers));

    private MediaTime TimeFromSeconds(double value, KeyModifiers modifiers)
    {
        if ((modifiers & KeyModifiers.Alt) != 0)
        {
            return new((long)Math.Round(value * 1000), 1000);
        }

        var frame = (long)Math.Round(value * document.FrameRate.Numerator / document.FrameRate.Denominator);
        return new(checked(frame * document.FrameRate.Denominator), document.FrameRate.Numerator);
    }

    private TimelineKeyframeMarker? FindKeyframe(Point point)
    {
        if (!BodyRectangle().Contains(point) || IsEffectClipExpanderPoint(point))
        {
            return null;
        }
        TimelineKeyframeMarker? hit = null;
        var nearest = 81d;
        foreach (var marker in GetMarkers())
        {
            var offset = point - marker.Position;
            var distance = offset.X * offset.X + offset.Y * offset.Y;
            if (distance <= 81 && (hit is null || distance < nearest || distance.Equals(nearest) &&
                KeyframeHitPriority(marker) > KeyframeHitPriority(hit)))
            {
                hit = marker;
                nearest = distance;
            }
        }
        return hit;
    }

    private int KeyframeHitPriority(TimelineKeyframeMarker marker) => IsSelectedMaskTarget(marker.Identity.LayerId, marker.Identity.Target)
        ? 2 : marker.Identity.LayerId == selectedLayer?.Id ? 1 : 0;

    private void CacheSnapBoundaries(Guid excludedLayerId, Guid? alsoExcludedLayerId = null)
    {
        var clips = layersById.Values.Where(layer => layer.Id != excludedLayerId && layer.Id != alsoExcludedLayerId &&
            !movingClips.ContainsKey(layer.Id));
        snapBoundaries = clips.SelectMany(layer => new[] { layer.Start, layer.End }).Distinct().Order().ToArray();
        speakerClipSnapBoundaries = SpeakerOf(excludedLayerId) is { } speaker
            ? clips.Where(layer => SpeakerOf(layer.Id) is not { } other || other == speaker)
                .SelectMany(layer => new[] { layer.Start, layer.End }).Distinct().Order().ToArray()
            : null;
    }

    private bool ShouldSnap(KeyModifiers modifiers) => IsSnapEnabled && (modifiers & KeyModifiers.Alt) == 0;

    private MediaTime QuantizeEdit(MediaTime value, KeyModifiers modifiers)
    {
        return IsStepEnabled && (modifiers & KeyModifiers.Alt) == 0
            ? TimelineQuantization.Quantize(value, TimelineTimeScale.MinorStep(PixelsPerSecond)) : value;
    }

    private MediaTime SnapEdit(MediaTime value, KeyModifiers modifiers, MediaTime? additionalBoundary = null)
    {
        var result = QuantizeEdit(value, modifiers);
        if (!ShouldSnap(modifiers))
        {
            return result;
        }

        var snap = TimelineQuantization.ResolveSnap(result, snapBoundaries, PixelsPerSecond, additionalBoundary);
        snapTarget = snap.Boundary;
        return snap.Value;
    }

    private double X(double time) => HeaderWidth + (time - ViewStart) * PixelsPerSecond;

    private static double Seconds(MediaTime time) => (double)time.Numerator / time.Denominator;

    private static MediaTime Max(MediaTime first, MediaTime second) => first >= second ? first : second;

    private static MediaTime Min(MediaTime first, MediaTime second) => first <= second ? first : second;

    private void DrawText(DrawingContext context, string text, Point origin, IBrush foreground, double size)
    {
        var layout = GetTextLayout(text, size, foreground);
        layout.Draw(context, origin);
    }

    private void DrawCenteredText(DrawingContext context, string text, Rect rectangle, IBrush brush, double size)
    {
        var layout = GetTextLayout(text, size, brush,
            rectangle.Height, Math.Max(0.01, rectangle.Width));
        layout.Draw(context, WorkbenchTextFormatting.CenteredOrigin(layout, rectangle));
    }

    private void DrawExpander(DrawingContext context, Rect rectangle, bool collapsed)
    {
        var center = rectangle.Center;
        var geometry = new StreamGeometry();
        using (var shape = geometry.Open())
        {
            shape.BeginFigure(center + (collapsed ? new Vector(-3, -5) : new Vector(-5, -3)), true);
            shape.LineTo(center + (collapsed ? new Vector(3, 0) : new Vector(5, -3)));
            shape.LineTo(center + (collapsed ? new Vector(-3, 5) : new Vector(0, 3)));
            shape.EndFigure(true);
        }
        context.DrawGeometry(drawingPalette.Foreground, null, geometry);
    }
}
