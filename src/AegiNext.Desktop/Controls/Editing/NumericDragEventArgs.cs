using Avalonia.Interactivity;

namespace AegiNext.Desktop.Controls;

/// <summary>Describe the original text and input identity of the numerical title gesture. The commitment is taken by the consumer.</summary>
public sealed class NumericDragEventArgs : RoutedEventArgs
{
    /// <summary>Created gesture notification for numerical titles.</summary>
    public NumericDragEventArgs(RoutedEvent routedEvent, NumericDraftInput input, string originalText, string finalText)
        : base(routedEvent)
    {
        Input = input;
        OriginalText = originalText;
        FinalText = finalText;
    }

    /// <summary>Gains the input controls that are frozen at the beginning of the gesture.</summary>
    public NumericDraftInput Input { get; }

    /// <summary>The original draft obtained at the start of the gesture.</summary>
    public string OriginalText { get; }

    /// <summary>The original draft at the time of notification.</summary>
    public string FinalText { get; }

    /// <summary>Check if the original draft has changed.</summary>
    public bool Changed => OriginalText != FinalText;
}
