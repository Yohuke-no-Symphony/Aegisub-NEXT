namespace AegiNext.Desktop.Settings;

/// <summary>A committed color change scoped to one theme.</summary>
public sealed class SettingsColorsChangedEventArgs(bool isLight, string accentColor, InterfacePalette palette,
    AudioGraphPalette audioGraph, TimelineClipPalette timelineClips, TimelineGridPalette timelineGrid) : EventArgs
{
    public bool IsLight { get; } = isLight;
    public string AccentColor { get; } = accentColor;
    public InterfacePalette Palette { get; } = palette;
    public AudioGraphPalette AudioGraph { get; } = audioGraph;
    public TimelineClipPalette TimelineClips { get; } = timelineClips;
    public TimelineGridPalette TimelineGrid { get; } = timelineGrid;

    /// <summary>Merge only the edited scheme into the latest preferences.</summary>
    public WorkbenchPreferences ApplyTo(WorkbenchPreferences preferences)
    {
        return IsLight
            ? preferences with
            {
                LightAccentColor = AccentColor, LightPalette = Palette, LightAudioGraph = AudioGraph,
                LightTimelineClips = TimelineClips, LightTimelineGrid = TimelineGrid
            }
            : preferences with
            {
                AccentColor = AccentColor, DarkPalette = Palette, AudioGraph = AudioGraph,
                TimelineClips = TimelineClips, TimelineGrid = TimelineGrid
            };
    }
}
