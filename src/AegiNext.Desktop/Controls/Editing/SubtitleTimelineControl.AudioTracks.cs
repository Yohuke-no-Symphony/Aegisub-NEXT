using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const double AUDIO_TRACK_GRIP_HEIGHT = 20;
    private const double WHEEL_HEIGHT_STEP = 4;
    private static readonly Cursor audioTrackResizeCursor = new(StandardCursorType.SizeNorthSouth);
    private TimelineAudioTrackHeights audioTrackHeights = new();
    private (TimelineAudioTrack Track, double StartY, double StartHeight, double Height, double VerticalOffset)? audioTrackResize;
    private double spectrumTrackHeight;
    private double waveformTrackHeight;

    internal event EventHandler<TimelineAudioTrackHeightChangedEventArgs>? AudioTrackHeightChanged;

    public static readonly StyledProperty<bool> ShowAudioOnSeparateTracksProperty =
        AvaloniaProperty.Register<SubtitleTimelineControl, bool>(nameof(ShowAudioOnSeparateTracks));

    /// <summary>The opened audio waveform will be drawn as separate tracks at the top of the timeline.</summary>
    public bool ShowAudioOnSeparateTracks
    {
        get => GetValue(ShowAudioOnSeparateTracksProperty);
        set => SetValue(ShowAudioOnSeparateTracksProperty, value);
    }

    private double AudioTracksHeight => spectrumTrackHeight + waveformTrackHeight;
    private double AudioTracksY => RulerHeight - viewport.VerticalOffset;

    private bool IsAudioTrackAt(double y) => y >= RulerHeight && y < AudioTracksY + AudioTracksHeight;

    internal void SetAudioTrackHeights(TimelineAudioTrackHeights heights)
    {
        if (audioTrackHeights != heights)
        {
            audioTrackHeights = heights;
            RefreshAudioTrackLayout();
        }
    }

    private void RefreshAudioTrackLayout(bool resizing = false, double? verticalOffset = null)
    {
        if (!resizing && audioTrackResize.HasValue)
        {
            FinishAudioTrackResize(false);
            return;
        }

        var heights = audioTrackResize is { } resize ? audioTrackHeights.WithHeight(resize.Track, resize.Height) : audioTrackHeights;
        var spectrumHeight = ShowAudioOnSeparateTracks && IsSpectrumVisible ? heights.Spectrogram : 0;
        var waveformHeight = ShowAudioOnSeparateTracks && IsWaveformVisible ? heights.Waveform : 0;
        if (spectrumTrackHeight.Equals(spectrumHeight) && waveformTrackHeight.Equals(waveformHeight))
        {
            return;
        }

        spectrumTrackHeight = spectrumHeight;
        waveformTrackHeight = waveformHeight;
        if (HasActiveDrag && !IsSeeking && !resizing)
        {
            CancelDrag();
        }
        ClearHover();
        ClearTrackButtonHover();
        DisposeDrawingCaches();
        PublishViewport(viewport with { VerticalOffset = verticalOffset ?? viewport.VerticalOffset }, false);
        interactionOverlay.InvalidateVisual();
        InvalidateVisual();
    }

    internal Rect? GetAudioTrackHeaderRectangle(TimelineAudioTrack track)
    {
        var spectrum = track == TimelineAudioTrack.SPECTROGRAM;
        var height = spectrum ? spectrumTrackHeight : waveformTrackHeight;
        return height > 0 ? new Rect(0, AudioTracksY + (spectrum ? 0 : spectrumTrackHeight), HeaderWidth, height) : null;
    }

    private TimelineAudioTrack? AudioHeaderTrackAt(Point point)
    {
        if (point.X < 0 || point.X >= HeaderWidth || point.Y >= Bounds.Height || !IsAudioTrackAt(point.Y))
        {
            return null;
        }

        return point.Y < AudioTracksY + spectrumTrackHeight ? TimelineAudioTrack.SPECTROGRAM : TimelineAudioTrack.WAVEFORM;
    }

    private TimelineAudioTrack? AudioTrackGripAt(Point point)
    {
        if (AudioHeaderTrackAt(point) is not { } track || GetAudioTrackHeaderRectangle(track) is not { } header ||
            header.Bottom > Bounds.Height || point.Y < header.Bottom - AUDIO_TRACK_GRIP_HEIGHT)
        {
            return null;
        }

        return track;
    }

    private bool TryResizeAudioTrackWithWheel(PointerWheelEventArgs e)
    {
        if (!double.IsFinite(e.Delta.Y) || e.Delta.Y == 0 || AudioHeaderTrackAt(e.GetPosition(this)) is not { } track)
        {
            return false;
        }

        var height = audioTrackHeights.HeightFor(track) + e.Delta.Y * WHEEL_HEIGHT_STEP;
        CommitAudioTrackHeight(track, Math.Clamp(height, TimelineAudioTrackHeights.MINIMUM, TimelineAudioTrackHeights.MAXIMUM));
        return true;
    }

    private bool TryBeginAudioTrackResize(PointerPressedEventArgs e)
    {
        if (dragMode == TimelineDragMode.AUDIO_TRACK_RESIZE)
        {
            if (e.Pointer != capturedPointer)
            {
                FinishAudioTrackResize(false);
            }
            e.Handled = true;
            return true;
        }

        var point = e.GetPosition(this);
        if ((e.Pointer.Type != PointerType.Touch && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) ||
            AudioTrackGripAt(point) is not { } track)
        {
            return false;
        }

        CancelGesture();
        Focus();
        var height = audioTrackHeights.HeightFor(track);
        audioTrackResize = (track, point.Y, height, height, viewport.VerticalOffset);
        dragMode = TimelineDragMode.AUDIO_TRACK_RESIZE;
        capturedPointer = e.Pointer;
        e.Pointer.Capture(this);
        Cursor = audioTrackResizeCursor;
        e.Handled = true;
        return true;
    }

    private void UpdateAudioTrackResize(double y)
    {
        if (audioTrackResize is not { } resize)
        {
            return;
        }

        resize.Height = Math.Clamp(resize.StartHeight + y - resize.StartY,
            TimelineAudioTrackHeights.MINIMUM, TimelineAudioTrackHeights.MAXIMUM);
        audioTrackResize = resize;
        if (VisualRoot is not null)
        {
            DeferViewportDrawingCache();
        }
        RefreshAudioTrackLayout(true, resize.VerticalOffset);
    }

    private void FinishAudioTrackResize(bool commit)
    {
        var resize = audioTrackResize!.Value;
        audioTrackResize = null;
        dragMode = TimelineDragMode.NONE;
        var pointer = capturedPointer;
        capturedPointer = null;
        pointer?.Capture(null);
        Cursor = null;
        if (commit)
        {
            CommitAudioTrackHeight(resize.Track, resize.Height);
        }
        else
        {
            RefreshAudioTrackLayout(verticalOffset: resize.VerticalOffset);
        }
    }

    private void CommitAudioTrackHeight(TimelineAudioTrack track, double height)
    {
        var heights = audioTrackHeights.WithHeight(track, height);
        if (audioTrackHeights != heights)
        {
            SetAudioTrackHeights(heights);
            AudioTrackHeightChanged?.Invoke(this, new(track, height));
        }
    }

    private void DrawAudioTracks(DrawingContext context, Rect body)
    {
        var waveY = AudioTracksY + spectrumTrackHeight;
        if (IsAudioTrackInViewport(AudioTracksY, spectrumTrackHeight))
        {
            DrawSpectrograms(context, new(body.Left, AudioTracksY, body.Width, spectrumTrackHeight));
            context.DrawLine(gridPens.TrackSeparator, new(body.Left, waveY), new(body.Right, waveY));
        }
        if (!IsAudioTrackInViewport(waveY, waveformTrackHeight))
        {
            return;
        }

        // The waveform caches the geometry within the track's coordinates. Vertical scrolling only translates the cached results.
        using (context.PushTransform(Matrix.CreateTranslation(0, waveY)))
        {
            DrawWaveform(context, new(body.Left, 0, body.Width, waveformTrackHeight));
        }
        var bottom = waveY + waveformTrackHeight;
        context.DrawLine(gridPens.TrackSeparator, new(body.Left, bottom), new(body.Right, bottom));
    }

    private void DrawAudioTrackHeaders(DrawingContext context)
    {
        if (AudioTracksHeight <= 0)
        {
            return;
        }

        using var clip = context.PushClip(new Rect(0, RulerHeight, HeaderWidth, BodyRectangle().Height));
        DrawAudioTrackHeader(context, TimelineAudioTrack.SPECTROGRAM, "Workbench.TimelineSpectrogramTrack");
        DrawAudioTrackHeader(context, TimelineAudioTrack.WAVEFORM, "Workbench.TimelineWaveformTrack");
    }

    private void DrawAudioTrackHeader(DrawingContext context, TimelineAudioTrack track, string titleKey)
    {
        if (GetAudioTrackHeaderRectangle(track) is not { } rectangle || !IsAudioTrackInViewport(rectangle.Y, rectangle.Height))
        {
            return;
        }

        context.DrawRectangle(drawingPalette.Track, null, rectangle);
        context.DrawLine(gridPens.TrackSeparator, rectangle.BottomLeft, rectangle.BottomRight);
        var title = new Rect(8, rectangle.Center.Y - 14, Math.Max(0, HeaderWidth - 16), 20);
        DrawCenteredText(context, Localization.Get(titleKey), title, drawingPalette.Foreground, 11);
        var gripWidth = Math.Min(26, rectangle.Width);
        context.DrawRectangle(drawingPalette.Foreground, null,
            new Rect(rectangle.Center.X - gripWidth / 2, rectangle.Bottom - 5, gripWidth, 2), 1, 1);
    }

    private bool IsAudioTrackInViewport(double y, double height) => height > 0 && y < Bounds.Height && y + height > RulerHeight;
}
