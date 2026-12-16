namespace AegiNext.Desktop.Layouts;

/// <summary>Fix the historical built-in layout structure to avoid the impact of new preset column arrangements and ratio changes on the recognition of old layouts.</summary>
internal static class WorkspaceLayoutPresetHistory
{
    internal static WorkspaceLayoutSnapshot? Find(string presetId, int version, IReadOnlyList<string> panelIds)
    {
        var previous = version switch
        {
            >= 7 and <= 10 when presetId == WorkspaceLayoutPresets.STANDARD => versionTenStandard,
            7 => VersionSeven(presetId),
            6 => VersionSix(presetId),
            1 or 2 or 3 or 4 or 5 => VersionFive(presetId),
            _ => null
        };
        if (previous is null)
        {
            return null;
        }
        var included = panelIds.ToHashSet(StringComparer.Ordinal);
        return previous with
        {
            Version = version,
            Main = IncludePanels(previous.Main, included),
            HiddenPanelIds = previous.HiddenPanelIds.Where(included.Contains).ToArray()
        };
    }

    private static readonly WorkspaceLayoutSnapshot versionTenStandard = new()
    {
        Version = 10,
        Main = WorkspaceLayoutPresets.Split("vertical", 1,
            WorkspaceLayoutPresets.Split("horizontal", 0.58,
                WorkspaceLayoutPresets.Split("vertical", 0.75,
                    WorkspaceLayoutPresets.Tabs(0.16, "drawingTools"),
                    WorkspaceLayoutPresets.Tabs(0.84, "preview")),
                WorkspaceLayoutPresets.Tabs(0.25, "styles", "effects", "effectPresets", "masks", "export", "assets")),
            WorkspaceLayoutPresets.Tabs(0.19, "timeline"),
            WorkspaceLayoutPresets.Tabs(0.23, "subtitles", "log")),
        HiddenPanelIds = ["subtitleDetails", "videoInfo", "speechAnalysis"],
        FocusedPanelId = "preview"
    };

    private static WorkspaceLayoutSnapshot? VersionSeven(string presetId) => presetId switch
    {
        WorkspaceLayoutPresets.EFFECTS => new()
        {
            Version = 7,
            Main = WorkspaceLayoutPresets.Split("vertical", 1,
                WorkspaceLayoutPresets.Split("horizontal", 0.72,
                    WorkspaceLayoutPresets.Split("vertical", 0.66,
                        WorkspaceLayoutPresets.Tabs(0.16, "drawingTools"),
                        WorkspaceLayoutPresets.Tabs(0.84, "preview")),
                    WorkspaceLayoutPresets.Tabs(0.34, "effects", "masks", "styles", "assets")),
                WorkspaceLayoutPresets.Tabs(0.28, "timeline", "log")),
            HiddenPanelIds = ["subtitles", "export", "subtitleDetails"],
            FocusedPanelId = "effects"
        },
        WorkspaceLayoutPresets.TIMING or WorkspaceLayoutPresets.ENCODE => VersionSix(presetId) is { } previous
            ? previous with { Version = 7 }
            : null,
        _ => null
    };

    private static WorkspaceLayoutSnapshot? VersionSix(string presetId) => presetId switch
    {
        WorkspaceLayoutPresets.STANDARD => new()
        {
            Version = 6,
            Main = WorkspaceLayoutPresets.Split("vertical", 1,
                WorkspaceLayoutPresets.Split("horizontal", 0.58,
                    WorkspaceLayoutPresets.Tabs(0.10, "drawingTools"),
                    WorkspaceLayoutPresets.Tabs(0.65, "preview"),
                    WorkspaceLayoutPresets.Tabs(0.25, "styles", "effects", "masks", "export", "assets")),
                WorkspaceLayoutPresets.Tabs(0.19, "timeline"),
                WorkspaceLayoutPresets.Tabs(0.23, "subtitles", "log")),
            HiddenPanelIds = ["subtitleDetails"], FocusedPanelId = "preview"
        },
        WorkspaceLayoutPresets.EFFECTS => new()
        {
            Version = 6,
            Main = WorkspaceLayoutPresets.Split("vertical", 1,
                WorkspaceLayoutPresets.Split("horizontal", 0.72,
                    WorkspaceLayoutPresets.Tabs(0.10, "drawingTools"),
                    WorkspaceLayoutPresets.Tabs(0.56, "preview"),
                    WorkspaceLayoutPresets.Tabs(0.34, "effects", "masks", "styles", "assets")),
                WorkspaceLayoutPresets.Tabs(0.28, "timeline", "log")),
            HiddenPanelIds = ["subtitles", "export", "subtitleDetails"], FocusedPanelId = "effects"
        },
        WorkspaceLayoutPresets.TIMING or WorkspaceLayoutPresets.ENCODE => VersionFive(presetId) is { } previous
            ? previous with { Version = 6, HiddenPanelIds = [.. previous.HiddenPanelIds, "drawingTools"] }
            : null,
        _ => null
    };

    private static WorkspaceLayoutSnapshot? VersionFive(string presetId) => presetId switch
    {
        WorkspaceLayoutPresets.STANDARD => new()
        {
            Version = 5,
            Main = WorkspaceLayoutPresets.Split("vertical", 1,
                WorkspaceLayoutPresets.Split("horizontal", 0.58,
                    WorkspaceLayoutPresets.Tabs(0.75, "preview"),
                    WorkspaceLayoutPresets.Tabs(0.25, "styles", "effects", "masks", "export", "assets")),
                WorkspaceLayoutPresets.Tabs(0.19, "timeline"),
                WorkspaceLayoutPresets.Tabs(0.23, "subtitles", "log")),
            HiddenPanelIds = ["subtitleDetails"], FocusedPanelId = "preview"
        },
        WorkspaceLayoutPresets.TIMING => new()
        {
            Version = 5,
            Main = WorkspaceLayoutPresets.Split("vertical", 1,
                WorkspaceLayoutPresets.Split("horizontal", 0.7,
                    WorkspaceLayoutPresets.Tabs(0.58, "preview"), WorkspaceLayoutPresets.Tabs(0.42, "subtitles")),
                WorkspaceLayoutPresets.Tabs(0.3, "timeline", "log")),
            HiddenPanelIds = ["styles", "effects", "masks", "export", "subtitleDetails", "assets"],
            FocusedPanelId = "subtitles"
        },
        WorkspaceLayoutPresets.EFFECTS => new()
        {
            Version = 5,
            Main = WorkspaceLayoutPresets.Split("vertical", 1,
                WorkspaceLayoutPresets.Split("horizontal", 0.72,
                    WorkspaceLayoutPresets.Tabs(0.66, "preview"), WorkspaceLayoutPresets.Tabs(0.34, "effects", "masks", "styles", "assets")),
                WorkspaceLayoutPresets.Tabs(0.28, "timeline", "log")),
            HiddenPanelIds = ["subtitles", "export", "subtitleDetails"], FocusedPanelId = "effects"
        },
        WorkspaceLayoutPresets.ENCODE => new()
        {
            Version = 5,
            Main = WorkspaceLayoutPresets.Split("horizontal", 1,
                WorkspaceLayoutPresets.Tabs(0.66, "preview"), WorkspaceLayoutPresets.Tabs(0.34, "export", "log")),
            HiddenPanelIds = ["subtitles", "styles", "effects", "masks", "timeline", "subtitleDetails", "assets"],
            FocusedPanelId = "export"
        },
        _ => null
    };

    private static LayoutNodeSnapshot IncludePanels(LayoutNodeSnapshot node, HashSet<string> included) => node with
    {
        Children = node.Children.Where(child => child.PanelId is null || included.Contains(child.PanelId))
            .Select(child => IncludePanels(child, included)).ToArray()
    };
}
