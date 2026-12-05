using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

internal readonly record struct TimelineWaveformTile(long Start, long End, double LeftInset, double RightInset,
    StreamGeometry? Geometry);
