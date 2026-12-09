namespace AegiNext.Desktop.Settings;

/// <summary>用户选择的即时外观与语言设置。</summary>
public sealed class SettingsAppearanceChangedEventArgs(WorkbenchTheme theme, string language, bool windowMenuOnMac = false,
    bool timelineDragOffsetTooltipEnabled = true, bool timelineDragTimestampTooltipEnabled = true,
    bool timelineDragTimestampTooltipOnClick = true, bool showAudioOnSeparateTracks = false) : EventArgs
{
    public WorkbenchTheme Theme { get; } = theme;
    public string Language { get; } = language;
    public bool WindowMenuOnMac { get; } = windowMenuOnMac;
    public bool TimelineDragOffsetTooltipEnabled { get; } = timelineDragOffsetTooltipEnabled;
    public bool TimelineDragTimestampTooltipEnabled { get; } = timelineDragTimestampTooltipEnabled;
    public bool TimelineDragTimestampTooltipOnClick { get; } = timelineDragTimestampTooltipOnClick;
    public bool ShowAudioOnSeparateTracks { get; } = showAudioOnSeparateTracks;
}
