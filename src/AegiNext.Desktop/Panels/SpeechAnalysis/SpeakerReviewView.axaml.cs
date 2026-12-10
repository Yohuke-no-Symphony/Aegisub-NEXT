using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Panels.SpeechAnalysis;

internal sealed partial class SpeakerReviewView : UserControl
{
    private const double COMPACT_WIDTH = 760;
    private readonly Grid header;
    private readonly Grid body;
    private readonly Border review;
    private readonly Grid scope;
    private readonly WrapPanel options;
    private bool compact;

    public SpeakerReviewView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        header = this.FindControl<Grid>("SpeakerAnalysisHeader")!;
        body = this.FindControl<Grid>("SpeakerReviewBody")!;
        review = this.FindControl<Border>("SpeakerReviewDetails")!;
        scope = this.FindControl<Grid>("SpeakerScope")!;
        options = this.FindControl<WrapPanel>("SpeakerAnalysisOptions")!;
        SizeChanged += OnPanelSizeChanged;
    }

    private void OnPanelSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < COMPACT_WIDTH;
        if (compact == narrow)
        {
            return;
        }

        compact = narrow;
        header.RowSpacing = compact ? 8 : 0;
        Grid.SetColumnSpan(scope, compact ? 2 : 1);
        Grid.SetRow(options, compact ? 1 : 0);
        Grid.SetColumn(options, compact ? 0 : 1);
        Grid.SetColumnSpan(options, compact ? 2 : 1);

        body.ColumnDefinitions[1].Width = compact ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        body.RowDefinitions[1].Height = compact ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        body.ColumnSpacing = compact ? 0 : 12;
        body.RowSpacing = compact ? 8 : 0;
        Grid.SetRow(review, compact ? 1 : 0);
        Grid.SetColumn(review, compact ? 0 : 1);
    }
}
