using AegiNext.Desktop.Layouts;

namespace AegiNext.Desktop.Tests.Layouts;

public sealed class WorkspaceLayoutValidatorTests
{
    private static readonly string[] reorderedPanelIds = ["styles", "preview"];

    [Fact]
    public void StandardLayoutPairsPreviewAndSubtitlesAboveTheFullWidthTimeline()
    {
        var standard = new WorkspaceLayoutFile().Current;
        Assert.Equal("subtitles", standard.FocusedPanelId);
        Assert.Equal<string>(["videoInfo", "speechAnalysis"], standard.HiddenPanelIds);
        Assert.Empty(standard.Floating);
        var (top, timeline) = Split(standard.Main, "vertical", 0.5546);
        var (editing, styles) = Split(top, "horizontal", 0.7056);
        var (left, subtitles) = Split(editing, "horizontal", 0.5);
        var (preview, tools) = Split(left, "vertical", 0.8867);
        AssertTabs(preview, "preview");
        AssertTabs(tools, "drawingTools");
        AssertTabs(subtitles, "subtitles", "subtitleDetails");
        AssertTabs(styles, "styles", "effects", "effectPresets", "masks", "export", "assets");
        AssertTabs(timeline, "timeline", "log");
    }

    private static (LayoutNodeSnapshot, LayoutNodeSnapshot) Split(LayoutNodeSnapshot node, string orientation, double firstShare)
    {
        Assert.Equal("split", node.Kind);
        Assert.Equal(orientation, node.Orientation);
        Assert.Equal(2, node.Children.Count);
        Assert.Equal(firstShare, node.Children[0].Proportion, 4);
        Assert.Equal(1 - firstShare, node.Children[1].Proportion, 4);
        return (node.Children[0], node.Children[1]);
    }

    private static void AssertTabs(LayoutNodeSnapshot node, params string[] panelIds)
    {
        Assert.Equal("tabs", node.Kind);
        Assert.Equal(panelIds[0], node.ActivePanelId);
        Assert.Equal(panelIds, node.Children.Select(child => child.PanelId));
    }

    [Fact]
    public void FiveBuiltInLayoutsAreReadOnlyAndAccountForEveryPanel()
    {
        Assert.Equal(5, WorkspaceLayoutPresets.BuiltIn.Count);
        Assert.All(WorkspaceLayoutPresets.BuiltIn, preset =>
        {
            Assert.True(preset.IsReadOnly);
            Assert.Contains(WorkbenchPanelIds.VIDEO_INFO, preset.Layout.HiddenPanelIds);
            Assert.Contains(WorkbenchPanelIds.SPEECH_ANALYSIS, preset.Layout.HiddenPanelIds);
            WorkspaceLayoutValidator.Validate(preset.Layout);
        });
    }

    [Fact]
    public void SplitRatiosTabOrderActivePanelHiddenPanelsAndFloatingBoundsSurviveSerialization()
    {
        var layout = new WorkspaceLayoutSnapshot
        {
            Main = WorkspaceLayoutPresets.Split("vertical", 1,
                WorkspaceLayoutPresets.Tabs(0.72, WorkbenchPanelIds.STYLES, WorkbenchPanelIds.PREVIEW) with { ActivePanelId = WorkbenchPanelIds.PREVIEW },
                WorkspaceLayoutPresets.Tabs(0.28, WorkbenchPanelIds.TIMELINE)),
            Floating = [new() { X = -1440, Y = 200, Width = 800, Height = 560, Scaling = 2,
                Content = WorkspaceLayoutPresets.Tabs(1, WorkbenchPanelIds.EFFECTS, WorkbenchPanelIds.EXPORT) }],
            HiddenPanelIds = [WorkbenchPanelIds.SUBTITLES, WorkbenchPanelIds.LOG, WorkbenchPanelIds.SUBTITLE_DETAILS,
                WorkbenchPanelIds.MASKS, WorkbenchPanelIds.ASSETS, WorkbenchPanelIds.DRAWING_TOOLS, WorkbenchPanelIds.EFFECT_PRESETS, WorkbenchPanelIds.VIDEO_INFO, WorkbenchPanelIds.SPEECH_ANALYSIS],
            FocusedPanelId = WorkbenchPanelIds.EFFECTS
        };
        WorkspaceLayoutValidator.Validate(layout);
        var copy = System.Text.Json.JsonSerializer.Deserialize<WorkspaceLayoutSnapshot>(WorkspaceLayoutStore.Fingerprint(layout));

        Assert.NotNull(copy);
        Assert.Equal(0.72, copy.Main.Children[0].Proportion);
        Assert.Equal(reorderedPanelIds, copy.Main.Children[0].Children.Select(child => child.PanelId));
        Assert.Equal("preview", copy.Main.Children[0].ActivePanelId);
        Assert.Equal(-1440, Assert.Single(copy.Floating).X);
        Assert.Equal<string>(["subtitles", "log", "subtitleDetails", "masks", "assets", "drawingTools", "effectPresets", "videoInfo", "speechAnalysis"], copy.HiddenPanelIds);
        Assert.Equal("effects", copy.FocusedPanelId);
        WorkspaceLayoutValidator.Validate(copy);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("unknown")]
    [InlineData("ratio")]
    [InlineData("active")]
    [InlineData("bounds")]
    [InlineData("version")]
    public void InvalidSnapshotsAreRejectedBeforeAffectingHosts(string damage)
    {
        var source = WorkspaceLayoutPresets.BuiltIn.Single(preset => preset.Id == WorkspaceLayoutPresets.TIMING).Layout;
        var invalid = damage switch
        {
            "missing" => source with { HiddenPanelIds = [] },
            "duplicate" => source with { HiddenPanelIds = ["styles", "effects", "export", "preview"] },
            "unknown" => source with { HiddenPanelIds = ["styles", "effects", "other"] },
            "ratio" => source with { Main = source.Main with { Proportion = double.NaN } },
            "active" => source with { Main = WorkspaceLayoutPresets.Tabs(1, "preview") with { ActivePanelId = "effects" } },
            "bounds" => source with { Floating = [new() { Width = -1 }] },
            "version" => source with { Version = 99 },
            _ => throw new ArgumentException("Unknown damage.", nameof(damage))
        };
        Assert.Throws<InvalidDataException>(() => WorkspaceLayoutValidator.Validate(invalid));
    }
}
