namespace AegiNext.Desktop.Settings;

/// <summary>配色页面已提交的界面、音频图、时间线片段和网格颜色。</summary>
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
