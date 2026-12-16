using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

/// <summary>Renders a compact peak envelope with an optional normalized playback position.</summary>
internal sealed class WaveformPreview : Control
{
    private const double BAR_PITCH = 3;
    private const double BAR_WIDTH = 1.8;
    private StreamGeometry? envelope;

    public static readonly StyledProperty<ImmutableArray<float>> PeaksProperty =
        AvaloniaProperty.Register<WaveformPreview, ImmutableArray<float>>(nameof(Peaks));
    public static readonly StyledProperty<double?> ProgressProperty =
        AvaloniaProperty.Register<WaveformPreview, double?>(nameof(Progress));
    public static readonly StyledProperty<IBrush?> WaveBrushProperty =
        AvaloniaProperty.Register<WaveformPreview, IBrush?>(nameof(WaveBrush));
    public static readonly StyledProperty<IBrush?> PlayedBrushProperty =
        AvaloniaProperty.Register<WaveformPreview, IBrush?>(nameof(PlayedBrush));
    public static readonly StyledProperty<IBrush?> CursorBrushProperty =
        AvaloniaProperty.Register<WaveformPreview, IBrush?>(nameof(CursorBrush));

    static WaveformPreview()
    {
        AffectsRender<WaveformPreview>(PeaksProperty, ProgressProperty, WaveBrushProperty, PlayedBrushProperty, CursorBrushProperty);
    }

    public ImmutableArray<float> Peaks
    {
        get => GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    public double? Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public IBrush? WaveBrush
    {
        get => GetValue(WaveBrushProperty);
        set => SetValue(WaveBrushProperty, value);
    }

    public IBrush? PlayedBrush
    {
        get => GetValue(PlayedBrushProperty);
        set => SetValue(PlayedBrushProperty, value);
    }

    public IBrush? CursorBrush
    {
        get => GetValue(CursorBrushProperty);
        set => SetValue(CursorBrushProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PeaksProperty || change.Property == BoundsProperty)
        {
            envelope = null;
        }
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Bounds.Size;
        if (size.Width < BAR_PITCH || size.Height < BAR_WIDTH)
        {
            return;
        }
        if (Peaks.IsDefaultOrEmpty)
        {
            context.DrawLine(new Pen(WaveBrush), new(0, size.Height / 2), new(size.Width, size.Height / 2));
            return;
        }

        envelope ??= BuildEnvelope(Peaks.AsSpan(), size);
        context.DrawGeometry(null, new Pen(WaveBrush, BAR_WIDTH, lineCap: PenLineCap.Round), envelope);
        if (Progress is { } fraction)
        {
            var x = Math.Clamp(fraction, 0, 1) * size.Width;
            using (context.PushClip(new Rect(0, 0, x, size.Height)))
            {
                context.DrawGeometry(null, new Pen(PlayedBrush, BAR_WIDTH, lineCap: PenLineCap.Round), envelope);
            }
            context.DrawRectangle(CursorBrush, null, new Rect(Math.Clamp(x - 0.75, 0, size.Width - 1.5), 0, 1.5, size.Height));
        }
    }

    private static StreamGeometry BuildEnvelope(ReadOnlySpan<float> peaks, Size size)
    {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        var count = Math.Min(peaks.Length, (int)(size.Width / BAR_PITCH));
        var center = size.Height / 2;
        var index = 0;
        for (var bar = 0; bar < count; bar++)
        {
            var end = (bar + 1) * peaks.Length / count;
            var peak = 0f;
            while (index < end)
            {
                peak = Math.Max(peak, peaks[index++]);
            }
            var x = (bar + 0.5) * size.Width / count;
            var half = Math.Max(0.25, Math.Sqrt(peak) * (center - BAR_WIDTH / 2));
            path.BeginFigure(new(x, center - half), false);
            path.LineTo(new(x, center + half));
            path.EndFigure(false);
        }
        return geometry;
    }
}
