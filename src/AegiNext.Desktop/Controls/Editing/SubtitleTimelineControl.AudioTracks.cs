using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const double SPECTROGRAM_TRACK_HEIGHT = 68;
    private const double WAVEFORM_TRACK_HEIGHT = 44;
    private double spectrumTrackHeight;
    private double waveformTrackHeight;

    public static readonly StyledProperty<bool> ShowAudioOnSeparateTracksProperty =
        AvaloniaProperty.Register<SubtitleTimelineControl, bool>(nameof(ShowAudioOnSeparateTracks));

    /// <summary>将开启的音频图绘制为时间线顶部的独立轨道。</summary>
    public bool ShowAudioOnSeparateTracks
    {
        get => GetValue(ShowAudioOnSeparateTracksProperty);
        set => SetValue(ShowAudioOnSeparateTracksProperty, value);
    }

    private double AudioTracksHeight => spectrumTrackHeight + waveformTrackHeight;
    private double AudioTracksY => RulerHeight - viewport.VerticalOffset;

    private bool IsAudioTrackAt(double y) => y >= RulerHeight && y < AudioTracksY + AudioTracksHeight;

    private void RefreshAudioTrackLayout()
    {
        var spectrumHeight = ShowAudioOnSeparateTracks && IsSpectrumVisible ? SPECTROGRAM_TRACK_HEIGHT : 0;
        var waveformHeight = ShowAudioOnSeparateTracks && IsWaveformVisible ? WAVEFORM_TRACK_HEIGHT : 0;
        if (spectrumTrackHeight.Equals(spectrumHeight) && waveformTrackHeight.Equals(waveformHeight))
        {
            return;
        }

        spectrumTrackHeight = spectrumHeight;
        waveformTrackHeight = waveformHeight;
        if (HasActiveDrag && !IsSeeking)
        {
            CancelDrag();
        }
        ClearHover();
        ClearTrackButtonHover();
        DisposeDrawingCaches();
        PublishViewport(viewport, false);
        interactionOverlay.InvalidateVisual();
        InvalidateVisual();
    }

    private void DrawAudioTracks(DrawingContext context, Rect body)
    {
        var waveY = AudioTracksY + spectrumTrackHeight;
        if (IsAudioTrackInViewport(AudioTracksY, spectrumTrackHeight))
        {
            DrawSpectrograms(context, new(body.Left, AudioTracksY, body.Width, spectrumTrackHeight));
            context.DrawLine(drawingPalette.Grid, new(body.Left, waveY), new(body.Right, waveY));
        }
        if (!IsAudioTrackInViewport(waveY, waveformTrackHeight))
        {
            return;
        }

        // 波形在轨道局部坐标内缓存几何，纵向滚动只平移缓存结果。
        using (context.PushTransform(Matrix.CreateTranslation(0, waveY)))
        {
            DrawWaveform(context, new(body.Left, 0, body.Width, waveformTrackHeight));
        }
        var bottom = waveY + waveformTrackHeight;
        context.DrawLine(drawingPalette.Grid, new(body.Left, bottom), new(body.Right, bottom));
    }

    private void DrawAudioTrackHeaders(DrawingContext context)
    {
        if (AudioTracksHeight <= 0)
        {
            return;
        }

        using var clip = context.PushClip(new Rect(0, RulerHeight, HeaderWidth, BodyRectangle().Height));
        DrawAudioTrackHeader(context, AudioTracksY, spectrumTrackHeight, "Workbench.TimelineSpectrogramTrack");
        DrawAudioTrackHeader(context, AudioTracksY + spectrumTrackHeight, waveformTrackHeight, "Workbench.TimelineWaveformTrack");
    }

    private void DrawAudioTrackHeader(DrawingContext context, double y, double height, string titleKey)
    {
        if (!IsAudioTrackInViewport(y, height))
        {
            return;
        }

        var rectangle = new Rect(0, y, HeaderWidth, height);
        context.DrawRectangle(drawingPalette.Track, null, rectangle);
        context.DrawLine(drawingPalette.Grid, rectangle.BottomLeft, rectangle.BottomRight);
        var title = new Rect(8, rectangle.Center.Y - 10, Math.Max(0, HeaderWidth - 16), 20);
        DrawCenteredText(context, Localization.Get(titleKey), title, drawingPalette.Foreground, 11);
    }

    private bool IsAudioTrackInViewport(double y, double height) => height > 0 && y < Bounds.Height && y + height > RulerHeight;
}
