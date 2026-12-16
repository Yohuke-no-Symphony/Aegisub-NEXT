using Avalonia.Media;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>One weighted slice of a segmented bar, in legend order.</summary>
public readonly record struct ProgressSegment(long Weight, IBrush Brush);
