using System.Collections.Immutable;
using System.Globalization;
using AegiNext.Desktop.Settings.Koumori;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Media.Decoding;
using AegiNext.Desktop.Settings.Projects;
using AegiNext.Desktop.Settings.TimingPostProcessor;
using AegiNext.Desktop.Settings.Media;
using AegiNext.Desktop.Settings.AudioAnalysis;
using AegiNext.Desktop.Settings.Assets;
using AegiNext.Desktop.Updates;

namespace AegiNext.Desktop.Settings;

/// <summary>Desktop preferences that can be maintained over time and applied immediately.</summary>
public sealed record WorkbenchPreferences
{
    internal const double DEFAULT_TIMELINE_HEADER_WIDTH = 128;
    internal const double MINIMUM_TIMELINE_HEADER_WIDTH = 88;
    internal const string DEFAULT_ACCENT_COLOR = "#5273E8";
    public int Version { get; init; } = 1;
    public string Language { get; init; } = "system";
    public WorkbenchTheme Theme { get; init; }
    /// <summary>The original unprefixed color keys store the dark scheme for compatibility with existing settings files.</summary>
    public string AccentColor { get; init; } = DEFAULT_ACCENT_COLOR;
    public string LightAccentColor { get; init; } = DEFAULT_ACCENT_COLOR;
    public InterfacePalette LightPalette { get; init; } = InterfacePalette.Light;
    public InterfacePalette DarkPalette { get; init; } = InterfacePalette.Dark;
    public EffectCanvasPreferences EffectCanvas { get; init; } = new();
    public AudioGraphPalette AudioGraph { get; init; } = new();
    public AudioGraphPalette LightAudioGraph { get; init; } = AudioGraphPalettes.Get(0, isLight: true);
    public AudioAnalysisPreferences AudioAnalysis { get; init; } = new();
    public KoumoriPreferences Koumori { get; init; } = new();
    public TimelineClipPalette TimelineClips { get; init; } = new();
    public TimelineGridPalette TimelineGrid { get; init; } = new();
    public TimelineClipPalette LightTimelineClips { get; init; } = TimelineClipPalettes.Light;
    public TimelineGridPalette LightTimelineGrid { get; init; } = new();
    public ImmutableArray<ShortcutBinding> ShortcutBindings { get; init; } = ShortcutDefaults.CreateBindings();
    public float Volume { get; init; } = 1;
    public bool WindowMenuOnMac { get; init; }
    public PreviewQuality PreviewQuality { get; init; } = PreviewQuality.LOW;
    public VideoDecodeMode PreviewDecodeMode { get; init; } = VideoDecodeMode.Auto;
    public int SubtitleAuditionMilliseconds { get; init; } = 500;
    public int MaximumConcurrentTasks { get; init; } = 4;
    public bool AutoCheckUpdates { get; init; } = true;
    public UpdateChannel UpdateChannel { get; init; } = UpdateChannel.INCLUDE_PRERELEASE;
    public bool TimelineClassicTimingEnabled { get; init; }
    public double TimelineHeaderWidth { get; init; } = DEFAULT_TIMELINE_HEADER_WIDTH;
    public bool TimelineSnapEnabled { get; init; } = true;
    public bool TimelineStepEnabled { get; init; }
    public bool TimelineAutoSeekEnabled { get; init; }
    public bool TimelineDragOffsetTooltipEnabled { get; init; } = true;
    public bool TimelineDragTimestampTooltipEnabled { get; init; } = true;
    public bool TimelineDragTimestampTooltipOnClick { get; init; } = true;
    public bool TimelineSpectrumVisible { get; init; } = true;
    public bool TimelineWaveformVisible { get; init; } = true;
    public bool MaskSnapEnabled { get; init; } = true;
    public bool SubtitleListHideTimes { get; init; } = true;
    public bool SubtitleListHideDuration { get; init; } = true;
    public ImmutableArray<string> CollapsedEffectCategories { get; init; } = ["clip", "fill", "stroke", "shadow", "composite", "path", "animation"];
    public ProjectPreferences Projects { get; init; } = new();
    public AssetBrowserPreferences AssetBrowser { get; init; } = new();
    public TimingPostProcessorPreferences TimingPostProcessor { get; init; } = new();
    public ImmutableArray<AudioDeviceCalibration> AudioCalibrations { get; init; } = [];

    /// <summary>Reject any settings that involve unknown versions, languages, themes, invalid volume levels, or non-standard playback durations.</summary>
    public void Validate()
    {
        if (Version != 1 || !IsValidLanguage(Language) ||
            !double.IsFinite(TimelineHeaderWidth) || TimelineHeaderWidth < MINIMUM_TIMELINE_HEADER_WIDTH ||
            !Enum.IsDefined(Theme) || !Enum.IsDefined(PreviewQuality) || !Enum.IsDefined(PreviewDecodeMode) || !Enum.IsDefined(UpdateChannel) || !float.IsFinite(Volume) || Volume is < 0 or > 1 ||
            SubtitleAuditionMilliseconds < 1 || MaximumConcurrentTasks is < 1 or > 32 || !InterfacePalette.IsValidColor(AccentColor) ||
            !InterfacePalette.IsValidColor(LightAccentColor) || LightPalette is null || DarkPalette is null || ShortcutBindings.IsDefault ||
            EffectCanvas is null || LightAudioGraph is null || LightTimelineClips is null || LightTimelineGrid is null ||
            AudioGraph is null || AudioAnalysis is null || Koumori is null || TimelineClips is null || TimelineGrid is null ||
            Projects is null || AssetBrowser is null || TimingPostProcessor is null)
        {
            throw new InvalidDataException("The desktop preferences are invalid, or the version is not supported.");
        }

        if (CollapsedEffectCategories.IsDefault || CollapsedEffectCategories.Distinct().Count() != CollapsedEffectCategories.Length ||
            CollapsedEffectCategories.Any(category => category is not ("clip" or "transform" or "typography" or "fill" or "stroke" or "shadow" or "composite" or "mask" or "path" or "animation")))
        {
            throw new InvalidDataException("The preference for the effect panel category is invalid.");
        }
        LightPalette.Validate();
        DarkPalette.Validate();
        EffectCanvas.Validate();
        AudioGraph.Validate();
        LightAudioGraph.Validate();
        AudioAnalysis.Validate();
        Koumori.Validate();
        TimelineClips.Validate();
        TimelineGrid.Validate();
        LightTimelineClips.Validate();
        LightTimelineGrid.Validate();
        Projects.Validate();
        AssetBrowser.Validate();
        TimingPostProcessor.Validate();
        if (AudioCalibrations.IsDefault || AudioCalibrations.Length > 32 || AudioCalibrations.Any(value => value is null) ||
            AudioCalibrations.Select(value => (value.DeviceId, value.Backend, value.SampleRate, value.Channels)).Distinct().Count() != AudioCalibrations.Length)
        {
            throw new InvalidDataException("The audio device calibration settings are invalid, or there are duplicate devices.");
        }
        foreach (var calibration in AudioCalibrations)
        {
            calibration.Validate();
        }
        ShortcutConfiguration.Validate(ShortcutBindings);
        if (ShortcutBindings.Length != Enum.GetValues<WorkbenchCommand>().Length)
        {
            throw new InvalidDataException("The shortcut settings must include all commands. To disable certain commands, use an empty gesture.");
        }
    }

    private static bool IsValidLanguage(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (string.Equals(value, "system", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            return !CultureInfo.GetCultureInfo(value).Equals(CultureInfo.InvariantCulture);
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>It prefers snapshots based on the set values and shortcut keys.</summary>
    public bool Equals(WorkbenchPreferences? other)
    {
        return other is not null && Version == other.Version && Language == other.Language && Theme == other.Theme &&
               AccentColor == other.AccentColor && LightPalette == other.LightPalette && DarkPalette == other.DarkPalette &&
               EffectCanvas == other.EffectCanvas && LightAccentColor == other.LightAccentColor && LightAudioGraph == other.LightAudioGraph &&
               LightTimelineClips == other.LightTimelineClips && LightTimelineGrid == other.LightTimelineGrid &&
               AudioGraph == other.AudioGraph && AudioAnalysis == other.AudioAnalysis &&
               Koumori == other.Koumori && TimelineClips == other.TimelineClips && TimelineGrid == other.TimelineGrid &&
               Volume.Equals(other.Volume) && WindowMenuOnMac == other.WindowMenuOnMac && PreviewQuality == other.PreviewQuality && PreviewDecodeMode == other.PreviewDecodeMode &&
               SubtitleAuditionMilliseconds == other.SubtitleAuditionMilliseconds && MaximumConcurrentTasks == other.MaximumConcurrentTasks && TimelineClassicTimingEnabled == other.TimelineClassicTimingEnabled &&
               AutoCheckUpdates == other.AutoCheckUpdates && UpdateChannel == other.UpdateChannel &&
               TimelineHeaderWidth.Equals(other.TimelineHeaderWidth) &&
               TimelineSnapEnabled == other.TimelineSnapEnabled && TimelineStepEnabled == other.TimelineStepEnabled &&
               TimelineAutoSeekEnabled == other.TimelineAutoSeekEnabled &&
               TimelineDragOffsetTooltipEnabled == other.TimelineDragOffsetTooltipEnabled &&
               TimelineDragTimestampTooltipEnabled == other.TimelineDragTimestampTooltipEnabled &&
               TimelineDragTimestampTooltipOnClick == other.TimelineDragTimestampTooltipOnClick &&
               TimelineSpectrumVisible == other.TimelineSpectrumVisible && TimelineWaveformVisible == other.TimelineWaveformVisible &&
               MaskSnapEnabled == other.MaskSnapEnabled &&
               SubtitleListHideTimes == other.SubtitleListHideTimes && SubtitleListHideDuration == other.SubtitleListHideDuration &&
               CollapsedEffectCategories.AsSpan().SequenceEqual(other.CollapsedEffectCategories.AsSpan()) &&
               Projects == other.Projects && AssetBrowser == other.AssetBrowser && TimingPostProcessor == other.TimingPostProcessor &&
               AudioCalibrations.AsSpan().SequenceEqual(other.AudioCalibrations.AsSpan()) &&
               ShortcutBindings.AsSpan().SequenceEqual(other.ShortcutBindings.AsSpan());
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Version);
        hash.Add(Language);
        hash.Add(Theme);
        hash.Add(AccentColor);
        hash.Add(LightAccentColor);
        hash.Add(LightAudioGraph);
        hash.Add(LightTimelineClips);
        hash.Add(LightTimelineGrid);
        hash.Add(LightPalette);
        hash.Add(DarkPalette);
        hash.Add(EffectCanvas);
        hash.Add(AudioGraph);
        hash.Add(AudioAnalysis);
        hash.Add(Koumori);
        hash.Add(TimelineClips);
        hash.Add(TimelineGrid);
        hash.Add(Volume);
        hash.Add(WindowMenuOnMac);
        hash.Add(PreviewQuality);
        hash.Add(PreviewDecodeMode);
        hash.Add(SubtitleAuditionMilliseconds);
        hash.Add(MaximumConcurrentTasks);
        hash.Add(AutoCheckUpdates);
        hash.Add(UpdateChannel);
        hash.Add(TimelineClassicTimingEnabled);
        hash.Add(TimelineHeaderWidth);
        hash.Add(TimelineSnapEnabled);
        hash.Add(TimelineStepEnabled);
        hash.Add(TimelineAutoSeekEnabled);
        hash.Add(TimelineDragOffsetTooltipEnabled);
        hash.Add(TimelineDragTimestampTooltipEnabled);
        hash.Add(TimelineDragTimestampTooltipOnClick);
        hash.Add(TimelineSpectrumVisible);
        hash.Add(TimelineWaveformVisible);
        hash.Add(MaskSnapEnabled);
        hash.Add(SubtitleListHideTimes);
        hash.Add(SubtitleListHideDuration);
        foreach (var category in CollapsedEffectCategories)
        {
            hash.Add(category);
        }
        hash.Add(Projects);
        hash.Add(AssetBrowser);
        hash.Add(TimingPostProcessor);
        foreach (var calibration in AudioCalibrations)
        {
            hash.Add(calibration);
        }
        foreach (var binding in ShortcutBindings)
        {
            hash.Add(binding);
        }

        return hash.ToHashCode();
    }
}
