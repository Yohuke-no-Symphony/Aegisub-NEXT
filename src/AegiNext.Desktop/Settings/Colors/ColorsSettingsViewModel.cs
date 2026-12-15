using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.Colors;

/// <summary>The interface, audio diagram, and timeline personal color scheme in the draft have been submitted. The workbench will save and apply these settings after submission.</summary>
public sealed class ColorsSettingsViewModel : ObservableObject
{
    private bool updating;
    private string accentColor = WorkbenchPreferences.DEFAULT_ACCENT_COLOR;
    private InterfacePalette lightPalette = InterfacePalette.Light;
    private InterfacePalette darkPalette = InterfacePalette.Dark;
    private AudioGraphPalette audioGraph = new();
    private TimelineClipPalette timelineClips = new();
    private TimelineGridPalette timelineGrid = new();
    private readonly AudioGraphPaletteChoice[] schemes = Enumerable.Range(0, AudioGraphPalettes.CUSTOM_INDEX + 1)
        .Select(index => new AudioGraphPaletteChoice(index)).ToArray();

    /// <summary>Construct color inputs based on verified personal preferences, without holding any controls or projects.</summary>
    public ColorsSettingsViewModel(WorkbenchPreferences preferences)
    {
        InterfaceColors =
        [
            CreateRow("Settings.Interface.Background", p => p.Background, (p, color) => p with { Background = color }),
            CreateRow("Settings.Interface.Surface", p => p.Surface, (p, color) => p with { Surface = color }),
            CreateRow("Settings.Interface.Border", p => p.Border, (p, color) => p with { Border = color }),
            CreateRow("Settings.Interface.Foreground", p => p.Foreground, (p, color) => p with { Foreground = color }),
            CreateRow("Settings.Interface.Muted", p => p.Muted, (p, color) => p with { Muted = color }),
            CreateRow("Settings.Interface.Success", p => p.Success, (p, color) => p with { Success = color }),
            CreateRow("Settings.Interface.Warning", p => p.Warning, (p, color) => p with { Warning = color }),
            CreateRow("Settings.Interface.Error", p => p.Error, (p, color) => p with { Error = color })
        ];
        ResetColorsCommand = new(ResetColors);
        AccentDraft.Committed += (_, args) =>
        {
            accentColor = ColorHexCodec.Format(args.Value, false);
            AccentDraft.Load(args.Value with { Alpha = 1 });
            OnPropertyChanged(nameof(AccentColor));
            NotifyChanged();
        };
        LowDraft.Committed += (_, args) => CommitPalette(audioGraph with { UseClassicSpectrum = false, Low = ColorHexCodec.Format(args.Value, false) }, LowDraft);
        MidDraft.Committed += (_, args) => CommitPalette(audioGraph with { UseClassicSpectrum = false, Mid = ColorHexCodec.Format(args.Value, false) }, MidDraft);
        HighDraft.Committed += (_, args) => CommitPalette(audioGraph with { UseClassicSpectrum = false, High = ColorHexCodec.Format(args.Value, false) }, HighDraft);
        WaveformDraft.Committed += (_, args) => CommitPalette(audioGraph with { Waveform = ColorHexCodec.Format(args.Value, true) }, WaveformDraft);
        SelectedClipDraft.Committed += (_, args) => CommitTimelinePalette(timelineClips with { SelectedClip = ColorHexCodec.Format(args.Value, true) }, SelectedClipDraft);
        InactiveClipDraft.Committed += (_, args) => CommitTimelinePalette(timelineClips with { InactiveClip = ColorHexCodec.Format(args.Value, true) }, InactiveClipDraft);
        StartLineDraft.Committed += (_, args) => CommitTimelinePalette(timelineClips with { StartLine = ColorHexCodec.Format(args.Value, true) }, StartLineDraft);
        EndLineDraft.Committed += (_, args) => CommitTimelinePalette(timelineClips with { EndLine = ColorHexCodec.Format(args.Value, true) }, EndLineDraft);
        SelectedRangeFillDraft.Committed += (_, args) => CommitTimelinePalette(timelineClips with { SelectedRangeFill = ColorHexCodec.Format(args.Value, true) }, SelectedRangeFillDraft);
        InactiveRangeFillDraft.Committed += (_, args) => CommitTimelinePalette(timelineClips with { InactiveRangeFill = ColorHexCodec.Format(args.Value, true) }, InactiveRangeFillDraft);
        MediaRangeFillDraft.Committed += (_, args) => CommitTimelinePalette(timelineClips with { MediaRangeFill = ColorHexCodec.Format(args.Value, true) }, MediaRangeFillDraft);
        TimeGridLineDraft.Committed += (_, args) =>
            CommitGridPalette(timelineGrid with { TimeGridLine = ColorHexCodec.Format(args.Value, true) }, TimeGridLineDraft);
        TrackSeparatorDraft.Committed += (_, args) =>
            CommitGridPalette(timelineGrid with { TrackSeparator = ColorHexCodec.Format(args.Value, true) }, TrackSeparatorDraft);
        UpdatePreferences(preferences);
    }

    public event EventHandler<SettingsColorsChangedEventArgs>? Changed;
    public RelayCommand ResetColorsCommand { get; }
    public IReadOnlyList<InterfaceColorRow> InterfaceColors { get; }
    public ColorDraft AccentDraft { get; } = new() { IsAlphaEnabled = false };
    public ColorDraft LowDraft { get; } = new() { IsAlphaEnabled = false };
    public ColorDraft MidDraft { get; } = new() { IsAlphaEnabled = false };
    public ColorDraft HighDraft { get; } = new() { IsAlphaEnabled = false };
    public ColorDraft WaveformDraft { get; } = new();
    public ColorDraft SelectedClipDraft { get; } = new();
    public ColorDraft InactiveClipDraft { get; } = new();
    public ColorDraft StartLineDraft { get; } = new();
    public ColorDraft EndLineDraft { get; } = new();
    public ColorDraft SelectedRangeFillDraft { get; } = new();
    public ColorDraft InactiveRangeFillDraft { get; } = new();
    public ColorDraft MediaRangeFillDraft { get; } = new();
    public ColorDraft TimeGridLineDraft { get; } = new();
    public ColorDraft TrackSeparatorDraft { get; } = new();
    public string AccentColor => accentColor;
    public AudioGraphPalette AudioGraph => audioGraph;
    public TimelineClipPalette TimelineClips => timelineClips;
    public AudioGraphPaletteChoice[] Schemes => schemes;
    public AudioGraphPaletteChoice SelectedScheme
    {
        get => schemes[SchemeIndex];
        set
        {
            if (value is not null && schemes.Contains(value))
            {
                SchemeIndex = value.Index;
            }
        }
    }

    public int SchemeIndex
    {
        get => AudioGraphPalettes.IndexOf(audioGraph);
        set
        {
            if (updating || value == SchemeIndex || value < 0 || value > AudioGraphPalettes.CUSTOM_INDEX)
            {
                return;
            }

            if (new[] { LowDraft, MidDraft, HighDraft, WaveformDraft }.Any(draft => !draft.TryCommit(out _)))
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectedScheme));
                return;
            }

            audioGraph = value == AudioGraphPalettes.CUSTOM_INDEX
                ? audioGraph with { UseClassicSpectrum = false, AdaptToTheme = false }
                : AudioGraphPalettes.Get(value);
            LoadPalette(true);
            OnPropertyChanged(nameof(AudioGraph));
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedScheme));
            NotifyChanged();
        }
    }

    /// <summary>The settings have been applied, and any unfinished operations are retained. No events indicating user modifications will be generated.</summary>
    public void UpdatePreferences(WorkbenchPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        updating = true;
        try
        {
            LoadInterfaceColors(value, false);
            audioGraph = value.AudioGraph;
            timelineClips = value.TimelineClips;
            timelineGrid = value.TimelineGrid;
            LoadPalette(false);
            LoadTimelinePalette(false);
            LoadGridPalette(false);
            OnPropertyChanged(nameof(AccentColor));
            OnPropertyChanged(nameof(AudioGraph));
            OnPropertyChanged(nameof(TimelineClips));
            OnPropertyChanged(nameof(SchemeIndex));
            OnPropertyChanged(nameof(SelectedScheme));
            RefreshLanguage();
        }
        finally
        {
            updating = false;
        }
    }

    /// <summary>Instantly refresh the color names, keeping the color drafts and representation modes.</summary>
    public void RefreshLanguage()
    {
        var wasUpdating = updating;
        updating = true;
        try
        {
            var keys = new[] { "AudioClassic", "AudioIce", "AudioFire", "AudioGray", "AudioCustom" };
            for (var index = 0; index < schemes.Length; index++)
            {
                schemes[index].Label = Localization.Get("Settings." + keys[index]);
            }
            OnPropertyChanged(nameof(SchemeIndex));
            OnPropertyChanged(nameof(SelectedScheme));
            foreach (var row in InterfaceColors)
            {
                row.RefreshLanguage();
            }
            foreach (var draft in new[]
                     {
                         AccentDraft, LowDraft, MidDraft, HighDraft, WaveformDraft,
                         SelectedClipDraft, InactiveClipDraft, StartLineDraft, EndLineDraft, SelectedRangeFillDraft, InactiveRangeFillDraft,
                         MediaRangeFillDraft, TimeGridLineDraft, TrackSeparatorDraft
                     })
            {
                draft.RefreshLanguage();
            }
        }
        finally
        {
            updating = wasUpdating;
        }
    }

    private InterfaceColorRow CreateRow(string labelKey, Func<InterfacePalette, string> read,
        Func<InterfacePalette, string, InterfacePalette> write)
    {
        var row = new InterfaceColorRow(labelKey, read);
        row.Light.Committed += (_, args) =>
        {
            lightPalette = write(lightPalette, ColorHexCodec.Format(args.Value, false));
            row.Light.Load(args.Value);
            NotifyChanged();
        };
        row.Dark.Committed += (_, args) =>
        {
            darkPalette = write(darkPalette, ColorHexCodec.Format(args.Value, false));
            row.Dark.Load(args.Value);
            NotifyChanged();
        };
        return row;
    }

    private void LoadInterfaceColors(WorkbenchPreferences preferences, bool discardDrafts)
    {
        accentColor = preferences.AccentColor;
        lightPalette = preferences.LightPalette;
        darkPalette = preferences.DarkPalette;
        AccentDraft.Load(Parse(accentColor), discardDrafts);
        foreach (var row in InterfaceColors)
        {
            row.Light.Load(Parse(row.Read(lightPalette)), discardDrafts);
            row.Dark.Load(Parse(row.Read(darkPalette)), discardDrafts);
        }
    }

    private void CommitPalette(AudioGraphPalette value, ColorDraft committed)
    {
        audioGraph = value with { AdaptToTheme = false };
        committed.Load(committed.Value);
        LoadPalette(false);
        OnPropertyChanged(nameof(AudioGraph));
        OnPropertyChanged(nameof(SchemeIndex));
        OnPropertyChanged(nameof(SelectedScheme));
        NotifyChanged();
    }

    private void ResetColors()
    {
        var defaults = new WorkbenchPreferences();
        updating = true;
        try
        {
            LoadInterfaceColors(defaults, true);
            audioGraph = defaults.AudioGraph;
            timelineClips = defaults.TimelineClips;
            timelineGrid = defaults.TimelineGrid;
            LoadPalette(true);
            LoadTimelinePalette(true);
            LoadGridPalette(true);
            OnPropertyChanged(nameof(AccentColor));
            OnPropertyChanged(nameof(AudioGraph));
            OnPropertyChanged(nameof(TimelineClips));
            OnPropertyChanged(nameof(SchemeIndex));
            OnPropertyChanged(nameof(SelectedScheme));
        }
        finally
        {
            updating = false;
        }

        NotifyChanged();
    }

    private void LoadPalette(bool discardDrafts)
    {
        LowDraft.Load(Parse(audioGraph.Low), discardDrafts);
        MidDraft.Load(Parse(audioGraph.Mid), discardDrafts);
        HighDraft.Load(Parse(audioGraph.High), discardDrafts);
        WaveformDraft.Load(Parse(audioGraph.Waveform), discardDrafts);
    }

    private void CommitTimelinePalette(TimelineClipPalette value, ColorDraft committed)
    {
        timelineClips = value with { AdaptToTheme = false };
        committed.Load(committed.Value);
        LoadTimelinePalette(false);
        OnPropertyChanged(nameof(TimelineClips));
        NotifyChanged();
    }

    private void LoadTimelinePalette(bool discardDrafts)
    {
        SelectedClipDraft.Load(Parse(timelineClips.SelectedClip), discardDrafts);
        InactiveClipDraft.Load(Parse(timelineClips.InactiveClip), discardDrafts);
        StartLineDraft.Load(Parse(timelineClips.StartLine), discardDrafts);
        EndLineDraft.Load(Parse(timelineClips.EndLine), discardDrafts);
        SelectedRangeFillDraft.Load(Parse(timelineClips.SelectedRangeFill), discardDrafts);
        InactiveRangeFillDraft.Load(Parse(timelineClips.InactiveRangeFill), discardDrafts);
        MediaRangeFillDraft.Load(Parse(timelineClips.MediaRangeFill), discardDrafts);
    }

    private void CommitGridPalette(TimelineGridPalette value, ColorDraft committed)
    {
        timelineGrid = value;
        committed.Load(committed.Value);
        NotifyChanged();
    }

    private void LoadGridPalette(bool discardDrafts)
    {
        TimeGridLineDraft.Load(Parse(timelineGrid.TimeGridLine), discardDrafts);
        TrackSeparatorDraft.Load(Parse(timelineGrid.TrackSeparator), discardDrafts);
    }

    private void NotifyChanged()
    {
        if (!updating)
        {
            lightPalette.Validate();
            darkPalette.Validate();
            audioGraph.Validate();
            timelineClips.Validate();
            timelineGrid.Validate();
            Changed?.Invoke(this, new(accentColor, lightPalette, darkPalette, audioGraph, timelineClips, timelineGrid));
        }
    }

    private static SceneColor Parse(string value)
    {
        if (!ColorHexCodec.TryParse(value, 1, true, out var color))
        {
            throw new InvalidDataException("The color values are invalid.");
        }

        return color;
    }
}
