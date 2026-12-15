using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The subtitle is aligned as confirmed by the horizontal or vertical button groups.</summary>
public sealed class SubtitleAlignmentChangedEventArgs(TextAlignment alignment) : EventArgs
{
    /// <summary>The nine-grid formed by combining the two directions is aligned properly.</summary>
    public TextAlignment Alignment { get; } = alignment;
}
