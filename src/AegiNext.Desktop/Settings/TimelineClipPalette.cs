using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Settings;

/// <summary>Personal timeline color scheme: In HEX, use the sRGB and RGBA suffixes in order.</summary>
public sealed record TimelineClipPalette
{
    public bool AdaptToTheme { get; init; } = true;
    public string SelectedClip { get; init; } = "#4568DCB8";
    public string InactiveClip { get; init; } = "#8490A033";
    public string StartLine { get; init; } = "#75D4A4";
    public string EndLine { get; init; } = "#EB8795";
    public string SelectedRangeFill { get; init; } = "#5273E824";
    public string InactiveRangeFill { get; init; } = "#8792A010";
    public string MediaRangeFill { get; init; } = "#FFFFFF08";

    /// <summary>Verify the HEX clip that allows transparency, as well as the boundary lines and interval filling colors.</summary>
    public void Validate()
    {
        foreach (var text in new[] { SelectedClip, InactiveClip, StartLine, EndLine, SelectedRangeFill, InactiveRangeFill, MediaRangeFill })
        {
            if (text is null || !ColorHexCodec.TryParse(text, 1, true, out _))
            {
                throw new InvalidDataException("The color of the timeline clip must be a valid HEX color.");
            }
        }
    }
}
