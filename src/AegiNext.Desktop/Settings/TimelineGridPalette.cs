using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Settings;

/// <summary>The personal color scheme for the time scale lines and track separators uses sRGB HEX, with optional Alpha suffixes.</summary>
public sealed record TimelineGridPalette
{
    public string TimeGridLine { get; init; } = "#78869A10";
    public string TrackSeparator { get; init; } = "#78869A38";

    /// <summary>Verify the HEX color scheme for both types of lines.</summary>
    public void Validate()
    {
        if (TimeGridLine is null || !ColorHexCodec.TryParse(TimeGridLine, 1, true, out _) ||
            TrackSeparator is null || !ColorHexCodec.TryParse(TrackSeparator, 1, true, out _))
        {
            throw new InvalidDataException("The color of the timeline grid must be a valid HEX color.");
        }
    }
}
