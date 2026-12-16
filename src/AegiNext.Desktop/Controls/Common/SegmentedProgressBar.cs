using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>Displays the relative weights of a small number of segments and shares hover with a legend.</summary>
public sealed class SegmentedProgressBar : Grid
{
    public static readonly StyledProperty<IReadOnlyList<ProgressSegment>> SegmentsProperty =
        AvaloniaProperty.Register<SegmentedProgressBar, IReadOnlyList<ProgressSegment>>(nameof(Segments), []);
    public static readonly StyledProperty<int> HighlightedIndexProperty =
        AvaloniaProperty.Register<SegmentedProgressBar, int>(nameof(HighlightedIndex), -1);

    public IReadOnlyList<ProgressSegment> Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public int HighlightedIndex
    {
        get => GetValue(HighlightedIndexProperty);
        set => SetValue(HighlightedIndexProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SegmentsProperty)
        {
            Rebuild();
        }
        else if (change.Property == HighlightedIndexProperty)
        {
            for (var index = 0; index < Children.Count; index++)
            {
                Children[index].Opacity = HighlightedIndex < 0 || HighlightedIndex == index ? 1 : 0.28;
            }
        }
    }

    private void Rebuild()
    {
        SetCurrentValue(HighlightedIndexProperty, -1);
        Children.Clear();
        ColumnDefinitions.Clear();
        var total = Segments.Sum(segment => Math.Max(0d, segment.Weight));
        foreach (var segment in Segments)
        {
            var width = segment.Weight > 0 ? new GridLength(segment.Weight / total, GridUnitType.Star) : new GridLength(0);
            var slice = new Border { Background = segment.Brush, IsVisible = segment.Weight > 0 };
            SetColumn(slice, ColumnDefinitions.Count);
            ColumnDefinitions.Add(new(width));
            slice.PointerEntered += OnSegmentEntered;
            Children.Add(slice);
        }
    }

    private void OnSegmentEntered(object? sender, PointerEventArgs e)
    {
        SetCurrentValue(HighlightedIndexProperty, GetColumn((Control)sender!));
    }

    /// <inheritdoc />
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetCurrentValue(HighlightedIndexProperty, -1);
    }
}
