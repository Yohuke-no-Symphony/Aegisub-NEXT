namespace AegiNext.Desktop.Settings;

/// <summary>The color settings for the committed interface, audio clips, timeline clips, and grid colors.</summary>
public sealed class SettingsColorsChangedEventArgs(string accentColor, InterfacePalette lightPalette,
    InterfacePalette darkPalette, AudioGraphPalette audioGraph, TimelineClipPalette timelineClips, TimelineGridPalette timelineGrid) : EventArgs
{
    public string AccentColor { get; } = accentColor;
    public InterfacePalette LightPalette { get; } = lightPalette;
    public InterfacePalette DarkPalette { get; } = darkPalette;
    public AudioGraphPalette AudioGraph { get; } = audioGraph;
    public TimelineClipPalette TimelineClips { get; } = timelineClips;
    public TimelineGridPalette TimelineGrid { get; } = timelineGrid;
}
