namespace AegiNext.Desktop.Layouts;

internal static class WorkspaceLayoutPresets
{
    public const string STANDARD = "standard";
    public const string AEGISUB_CLASSIC = "aegisub-classic";
    public const string TIMING = "timing";
    public const string EFFECTS = "effects";
    public const string ENCODE = "encode";

    public static WorkspaceLayoutSnapshot Standard { get; } = new()
    {
        Main = Split("vertical", 1,
            Split("horizontal", 0.5546,
                Split("horizontal", 0.7056,
                    Split("vertical", 0.5,
                        Tabs(0.8867, WorkbenchPanelIds.PREVIEW),
                        Tabs(0.1133, WorkbenchPanelIds.DRAWING_TOOLS)),
                    Tabs(0.5, WorkbenchPanelIds.SUBTITLES, WorkbenchPanelIds.SUBTITLE_DETAILS)),
                Tabs(0.2944, WorkbenchPanelIds.STYLES, WorkbenchPanelIds.EFFECTS, WorkbenchPanelIds.EFFECT_PRESETS,
                    WorkbenchPanelIds.MASKS, WorkbenchPanelIds.EXPORT, WorkbenchPanelIds.ASSETS)),
            Tabs(0.4454, WorkbenchPanelIds.TIMELINE, WorkbenchPanelIds.LOG)),
        HiddenPanelIds = [WorkbenchPanelIds.VIDEO_INFO, WorkbenchPanelIds.SPEECH_ANALYSIS],
        FocusedPanelId = WorkbenchPanelIds.SUBTITLES
    };

    public static IReadOnlyList<WorkspaceLayoutPreset> BuiltIn { get; } =
    [
        new(STANDARD, STANDARD, true, Standard),
        new(AEGISUB_CLASSIC, AEGISUB_CLASSIC, true, new()
        {
            Main = Split("vertical", 1,
                Split("horizontal", 0.72,
                    Tabs(0.42, WorkbenchPanelIds.PREVIEW),
                    Split("vertical", 0.58,
                        Tabs(0.42, WorkbenchPanelIds.TIMELINE),
                        Tabs(0.58, WorkbenchPanelIds.SUBTITLE_DETAILS))),
                Tabs(0.28, WorkbenchPanelIds.SUBTITLES)),
            HiddenPanelIds = [WorkbenchPanelIds.STYLES, WorkbenchPanelIds.EFFECTS, WorkbenchPanelIds.EXPORT,
                WorkbenchPanelIds.LOG, WorkbenchPanelIds.MASKS, WorkbenchPanelIds.ASSETS,
                WorkbenchPanelIds.DRAWING_TOOLS, WorkbenchPanelIds.EFFECT_PRESETS, WorkbenchPanelIds.VIDEO_INFO, WorkbenchPanelIds.SPEECH_ANALYSIS],
            FocusedPanelId = WorkbenchPanelIds.SUBTITLE_DETAILS
        }),
        new(TIMING, TIMING, true, new()
        {
            Main = Split("vertical", 1,
                Split("horizontal", 0.7, Tabs(0.58, WorkbenchPanelIds.PREVIEW), Tabs(0.42, WorkbenchPanelIds.SUBTITLES)),
                Tabs(0.3, WorkbenchPanelIds.TIMELINE, WorkbenchPanelIds.LOG)),
            HiddenPanelIds = [WorkbenchPanelIds.STYLES, WorkbenchPanelIds.EFFECTS, WorkbenchPanelIds.MASKS,
                WorkbenchPanelIds.EXPORT, WorkbenchPanelIds.SUBTITLE_DETAILS, WorkbenchPanelIds.ASSETS,
                WorkbenchPanelIds.DRAWING_TOOLS, WorkbenchPanelIds.EFFECT_PRESETS, WorkbenchPanelIds.VIDEO_INFO, WorkbenchPanelIds.SPEECH_ANALYSIS],
            FocusedPanelId = WorkbenchPanelIds.SUBTITLES
        }),
        new(EFFECTS, EFFECTS, true, new()
        {
            Main = Split("vertical", 1,
                Split("horizontal", 0.72,
                    Split("vertical", 0.66,
                        Tabs(0.16, WorkbenchPanelIds.DRAWING_TOOLS),
                        Tabs(0.84, WorkbenchPanelIds.PREVIEW)),
                    Tabs(0.34, WorkbenchPanelIds.EFFECTS, WorkbenchPanelIds.EFFECT_PRESETS,
                        WorkbenchPanelIds.MASKS, WorkbenchPanelIds.STYLES, WorkbenchPanelIds.ASSETS)),
                Tabs(0.28, WorkbenchPanelIds.TIMELINE, WorkbenchPanelIds.LOG)),
            HiddenPanelIds = [WorkbenchPanelIds.SUBTITLES, WorkbenchPanelIds.EXPORT, WorkbenchPanelIds.SUBTITLE_DETAILS, WorkbenchPanelIds.VIDEO_INFO, WorkbenchPanelIds.SPEECH_ANALYSIS],
            FocusedPanelId = WorkbenchPanelIds.EFFECTS
        }),
        new(ENCODE, ENCODE, true, new()
        {
            Main = Split("horizontal", 1, Tabs(0.66, WorkbenchPanelIds.PREVIEW), Tabs(0.34, WorkbenchPanelIds.EXPORT, WorkbenchPanelIds.LOG)),
            HiddenPanelIds = [WorkbenchPanelIds.SUBTITLES, WorkbenchPanelIds.STYLES, WorkbenchPanelIds.EFFECTS,
                WorkbenchPanelIds.MASKS, WorkbenchPanelIds.TIMELINE, WorkbenchPanelIds.SUBTITLE_DETAILS,
                WorkbenchPanelIds.ASSETS, WorkbenchPanelIds.DRAWING_TOOLS, WorkbenchPanelIds.EFFECT_PRESETS, WorkbenchPanelIds.VIDEO_INFO, WorkbenchPanelIds.SPEECH_ANALYSIS],
            FocusedPanelId = WorkbenchPanelIds.EXPORT
        })
    ];

    internal static LayoutNodeSnapshot Tabs(double proportion, params string[] ids)
    {
        return new()
        {
            Kind = "tabs", Proportion = proportion, ActivePanelId = ids.FirstOrDefault(),
            Children = ids.Select(id => new LayoutNodeSnapshot { Kind = "panel", PanelId = id }).ToArray()
        };
    }

    internal static LayoutNodeSnapshot Split(string orientation, double proportion, params LayoutNodeSnapshot[] children)
    {
        return new() { Kind = "split", Orientation = orientation, Proportion = proportion, Children = children };
    }
}
