using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls;

/// <summary>Reuse the fixed row number column of the native text layout, draw it in the current viewport, and synchronize it with vertical scrolling.</summary>
public sealed class ScriptLineNumberMargin : Control
{
    private const double HORIZONTAL_PADDING = 6;
    private TextPresenter? presenter;
    private ScrollViewer? scroll;
    private TextLayout? sourceLayout;
    private double[] lineTops = [];
    private int[] lineNumbers = [];
    private double desiredWidth;
    private bool subscribed;

    internal void Connect(TextPresenter? textPresenter, ScrollViewer? scrollViewer)
    {
        Unsubscribe();
        presenter = textPresenter;
        scroll = scrollViewer;
        sourceLayout = null;
        lineTops = [];
        lineNumbers = [];
        if (this.IsAttachedToVisualTree())
        {
            Subscribe();
        }

        RefreshLayout();
    }

    /// <summary>Only the numbers on the currently visible rows are formatted, using the baseline of the corresponding native rows.</summary>
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (presenter is null || scroll is null || !presenter.IsAttachedToVisualTree())
        {
            return;
        }

        UpdateLayoutData();
        var origin = presenter.TranslatePoint(default, this);
        if (origin is null || sourceLayout is null || lineTops.Length == 0)
        {
            return;
        }

        var viewportTop = origin.Value.Y + scroll.Offset.Y;
        var viewport = new Rect(0, viewportTop, Bounds.Width, scroll.Viewport.Height).Intersect(new Rect(Bounds.Size));
        if (viewport.Height <= 0)
        {
            return;
        }

        var first = Array.BinarySearch(lineTops, viewport.Top - origin.Value.Y);
        first = first < 0 ? Math.Max(0, ~first - 1) : first;
        using var clip = context.PushClip(viewport);
        for (var index = first; index < sourceLayout.TextLines.Count; index++)
        {
            var top = origin.Value.Y + lineTops[index];
            if (top >= viewport.Bottom)
            {
                break;
            }

            if (lineNumbers[index] == 0)
            {
                continue;
            }

            var line = sourceLayout.TextLines[index];
            using var number = CreateNumberLayout(lineNumbers[index], line.Height);
            var y = top + line.Baseline - number.TextLines[0].Baseline;
            number.Draw(context, new(Bounds.Width - HORIZONTAL_PADDING - number.WidthIncludingTrailingWhitespace, y));
        }
    }

    /// <summary>Reserve the full width of the numbers according to the total number of rows in the current native layout.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        UpdateLayoutData();
        return new(desiredWidth, 0);
    }

    /// <summary>Restored layout and scrolling functionality for the current template component.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe();
        RefreshLayout();
    }

    /// <summary>Releases subscriptions and native layout references when the template is recreated or the host is removed.</summary>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Unsubscribe();
        sourceLayout = null;
        lineTops = [];
        lineNumbers = [];
        base.OnDetachedFromVisualTree(e);
    }

    private void Subscribe()
    {
        if (subscribed || presenter is null || scroll is null)
        {
            return;
        }

        presenter.PropertyChanged += PresenterPropertyChanged;
        presenter.LayoutUpdated += PresenterLayoutUpdated;
        scroll.PropertyChanged += ScrollPropertyChanged;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || presenter is null || scroll is null)
        {
            return;
        }

        presenter.PropertyChanged -= PresenterPropertyChanged;
        presenter.LayoutUpdated -= PresenterLayoutUpdated;
        scroll.PropertyChanged -= ScrollPropertyChanged;
        subscribed = false;
    }

    private void PresenterPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != BoundsProperty)
        {
            RefreshLayout();
        }
    }

    private void PresenterLayoutUpdated(object? sender, EventArgs e)
    {
        RefreshLayout();
    }

    private void ScrollPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ViewportProperty)
        {
            InvalidateVisual();
        }
    }

    private void RefreshLayout()
    {
        var previousWidth = desiredWidth;
        UpdateLayoutData();
        if (previousWidth != desiredWidth)
        {
            InvalidateMeasure();
        }

        InvalidateVisual();
    }

    private void UpdateLayoutData()
    {
        if (presenter is null)
        {
            desiredWidth = 0;
            return;
        }

        var layout = presenter.TextLayout;
        if (ReferenceEquals(layout, sourceLayout))
        {
            return;
        }

        sourceLayout = layout;
        lineTops = new double[layout.TextLines.Count + 1];
        lineNumbers = new int[layout.TextLines.Count];
        var lineNumber = 0;
        var startsSourceLine = true;
        for (var index = 0; index < layout.TextLines.Count; index++)
        {
            var line = layout.TextLines[index];
            lineTops[index + 1] = lineTops[index] + line.Height;
            if (startsSourceLine)
            {
                lineNumbers[index] = ++lineNumber;
            }
            startsSourceLine = line.NewLineLength > 0;
        }

        using var widestNumber = CreateNumberLayout(Math.Max(1, lineNumber), presenter.LineHeight);
        desiredWidth = Math.Ceiling(widestNumber.WidthIncludingTrailingWhitespace) + HORIZONTAL_PADDING * 2;
    }

    private TextLayout CreateNumberLayout(int number, double lineHeight)
    {
        var typeface = new Typeface(presenter!.FontFamily, presenter.FontStyle, presenter.FontWeight, presenter.FontStretch);
        return new(number.ToString(CultureInfo.InvariantCulture), typeface, presenter.FontSize, presenter.Foreground,
            lineHeight: lineHeight, letterSpacing: presenter.LetterSpacing, fontFeatures: presenter.FontFeatures);
    }
}
