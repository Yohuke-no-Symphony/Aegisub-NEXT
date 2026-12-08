using System.Collections.Immutable;
using AegiNext.Desktop.Settings.Assets;

namespace AegiNext.Desktop.Settings;

internal sealed record DesktopWorkspacePreferences
{
    public double TimelineHeaderWidth { get; init; }
    public bool TimelineClassicTimingEnabled { get; init; }
    public bool TimelineSnapEnabled { get; init; }
    public bool TimelineStepEnabled { get; init; }
    public bool TimelineAutoSeekEnabled { get; init; }
    public bool TimelineSpectrumVisible { get; init; }
    public bool TimelineWaveformVisible { get; init; }
    public bool MaskSnapEnabled { get; init; }
    public bool SubtitleListHideTimes { get; init; }
    public bool SubtitleListHideDuration { get; init; }
    public bool KoumoriSnapEnabled { get; init; }
    public ImmutableArray<string> CollapsedEffectCategories { get; init; }
    public AssetBrowserPreferences AssetBrowser { get; init; } = new();

    internal static DesktopWorkspacePreferences Capture(WorkbenchPreferences preferences) => new()
    {
        TimelineHeaderWidth = preferences.TimelineHeaderWidth,
        TimelineClassicTimingEnabled = preferences.TimelineClassicTimingEnabled,
        TimelineSnapEnabled = preferences.TimelineSnapEnabled,
        TimelineStepEnabled = preferences.TimelineStepEnabled,
        TimelineAutoSeekEnabled = preferences.TimelineAutoSeekEnabled,
        TimelineSpectrumVisible = preferences.TimelineSpectrumVisible,
        TimelineWaveformVisible = preferences.TimelineWaveformVisible,
        MaskSnapEnabled = preferences.MaskSnapEnabled,
        SubtitleListHideTimes = preferences.SubtitleListHideTimes,
        SubtitleListHideDuration = preferences.SubtitleListHideDuration,
        KoumoriSnapEnabled = preferences.Koumori.SnapEnabled,
        CollapsedEffectCategories = preferences.CollapsedEffectCategories,
        AssetBrowser = preferences.AssetBrowser
    };

    internal WorkbenchPreferences Apply(WorkbenchPreferences preferences) => preferences with
    {
        TimelineHeaderWidth = TimelineHeaderWidth,
        TimelineClassicTimingEnabled = TimelineClassicTimingEnabled,
        TimelineSnapEnabled = TimelineSnapEnabled,
        TimelineStepEnabled = TimelineStepEnabled,
        TimelineAutoSeekEnabled = TimelineAutoSeekEnabled,
        TimelineSpectrumVisible = TimelineSpectrumVisible,
        TimelineWaveformVisible = TimelineWaveformVisible,
        MaskSnapEnabled = MaskSnapEnabled,
        SubtitleListHideTimes = SubtitleListHideTimes,
        SubtitleListHideDuration = SubtitleListHideDuration,
        CollapsedEffectCategories = CollapsedEffectCategories,
        AssetBrowser = AssetBrowser,
        Koumori = preferences.Koumori with { SnapEnabled = KoumoriSnapEnabled }
    };
}
