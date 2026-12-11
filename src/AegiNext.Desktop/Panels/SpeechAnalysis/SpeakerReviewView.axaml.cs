using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Panels.SpeechAnalysis;

internal sealed partial class SpeakerReviewView : UserControl
{
    private const double COMPACT_LIBRARY_WIDTH = 360;
    private const double COMPACT_REVIEW_WIDTH = 760;
    private readonly Button library;
    private readonly Grid body;
    private readonly Border review;
    private bool compactReview;

    public SpeakerReviewView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        library = this.FindControl<Button>("SpeakerLibrary")!;
        body = this.FindControl<Grid>("SpeakerReviewBody")!;
        review = this.FindControl<Border>("SpeakerReviewDetails")!;
        SizeChanged += OnPanelSizeChanged;
    }

    private void OnPanelSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        library.Classes.Set("icon-button", e.NewSize.Width <= COMPACT_LIBRARY_WIDTH);

        var narrowReview = e.NewSize.Width < COMPACT_REVIEW_WIDTH;
        if (compactReview != narrowReview)
        {
            compactReview = narrowReview;
            body.ColumnDefinitions[1].Width = compactReview ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
            body.RowDefinitions[1].Height = compactReview ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            body.ColumnSpacing = compactReview ? 0 : 12;
            body.RowSpacing = compactReview ? 8 : 0;
            Grid.SetRow(review, compactReview ? 1 : 0);
            Grid.SetColumn(review, compactReview ? 0 : 1);
        }
    }
}
