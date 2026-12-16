using System.Text.Json;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Settings.Transfer;

namespace AegiNext.Desktop.Tests.Layouts;

public sealed class WorkspaceLayoutMigrationTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void UnmodifiedBuiltInsUpgradeWithoutReplacingPersonalCopies(int version)
    {
        foreach (var preset in WorkspaceLayoutPresets.BuiltIn)
        {
            var source = preset.Id == WorkspaceLayoutPresets.STANDARD ? PreviousStandard() : preset.Layout;
            var previous = source with
            {
                Version = version,
                HiddenPanelIds = source.HiddenPanelIds.Where(id => (version >= 10 || id != WorkbenchPanelIds.SPEECH_ANALYSIS) &&
                    (version >= 9 || id != WorkbenchPanelIds.VIDEO_INFO)).ToArray()
            };
            var updated = WorkspaceLayoutMigration.Upgrade(new()
            {
                Version = version, Current = previous, CurrentPresetId = preset.Id,
                Presets = [new("personal", "Personal", false, previous)]
            });
            Assert.Equal(WorkspaceLayoutStore.Fingerprint(preset.Layout), WorkspaceLayoutStore.Fingerprint(updated.Current));
            var copy = Assert.Single(updated.Presets).Layout;
            Assert.Same(previous.Main, copy.Main);
            Assert.Equal(source.HiddenPanelIds, copy.HiddenPanelIds);
            WorkspaceLayoutValidator.Validate(copy);
        }
    }

    [Fact]
    public void VersionTenStandardWithCustomFocusKeepsItsLayout()
    {
        var previous = PreviousStandard() with { FocusedPanelId = "styles" };
        var file = new WorkspaceLayoutFile { Version = 10, Current = previous };
        var restored = WorkspaceLayoutStore.Deserialize(JsonSerializer.SerializeToUtf8Bytes(file));
        var expected = previous with { Version = WorkspaceLayoutSnapshot.CURRENT_VERSION };
        Assert.Equal(WorkspaceLayoutStore.Fingerprint(expected), WorkspaceLayoutStore.Fingerprint(restored.Current));
    }

    [Fact]
    public void PortableVersionTenPresetsCanStillBeImported()
    {
        var previous = PreviousStandard();
        var portable = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 10,
            Presets = new[] { new WorkspaceLayoutPreset("personal", "Personal", false, previous) }
        });
        var restored = WorkspaceSettingsTransfer.ReadLayouts(portable);
        var expected = previous with { Version = WorkspaceLayoutSnapshot.CURRENT_VERSION };
        Assert.Equal(WorkspaceLayoutStore.Fingerprint(expected), WorkspaceLayoutStore.Fingerprint(Assert.Single(restored.Presets).Layout));
    }

    private static WorkspaceLayoutSnapshot PreviousStandard() => new()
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

    [Fact]
    public void VersionEightPersonalLayoutsKeepOpenEffectPresetsAndAddVideoInfoHidden()
    {
        var previous = new WorkspaceLayoutSnapshot
        {
            Version = 8,
            Main = WorkspaceLayoutPresets.Tabs(1, "preview", "styles"),
            Floating = [new()
            {
                X = -600, Y = 70, Width = 450, Height = 300, Scaling = 2,
                Content = WorkspaceLayoutPresets.Tabs(1, "effectPresets")
            }],
            HiddenPanelIds = ["timeline", "subtitles", "effects", "export", "log", "subtitleDetails", "masks", "assets", "drawingTools"],
            FocusedPanelId = "effectPresets"
        };
        var upgraded = WorkspaceLayoutMigration.Upgrade(new()
        {
            Version = 8, Current = previous, CurrentPresetId = "custom",
            Presets = [new("custom", "My layout", false, previous)]
        });

        var preset = Assert.Single(upgraded.Presets);
        Assert.Equal("custom", upgraded.CurrentPresetId);
        Assert.Equal("My layout", preset.Name);
        foreach (var layout in new[] { upgraded.Current, preset.Layout })
        {
            Assert.Equal(WorkspaceLayoutSnapshot.CURRENT_VERSION, layout.Version);
            Assert.Same(previous.Main, layout.Main);
            Assert.Same(previous.Floating, layout.Floating);
            Assert.Equal(previous.FocusedPanelId, layout.FocusedPanelId);
            Assert.Equal(previous.HiddenPanelIds.Concat(["videoInfo", "speechAnalysis"]), layout.HiddenPanelIds);
            WorkspaceLayoutValidator.Validate(layout);
        }
    }

    [Fact]
    public async Task LegacyCurrentAndAllPersonalPresetsKeepTopologyBoundsNamesAndSelection()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AegiNext-layout-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var legacy = new WorkspaceLayoutSnapshot
            {
                Version = 1,
                Main = WorkspaceLayoutPresets.Split("vertical", 1,
                    WorkspaceLayoutPresets.Tabs(0.65, "styles", "preview") with { ActivePanelId = "preview" },
                    WorkspaceLayoutPresets.Tabs(0.35, "timeline", "subtitles")),
                Floating = [new() { X = -800, Y = 123, Width = 710, Height = 480, Scaling = 2,
                    Content = WorkspaceLayoutPresets.Tabs(1, "effects") }],
                HiddenPanelIds = ["export"], FocusedPanelId = "effects"
            };
            var file = new WorkspaceLayoutFile
            {
                Version = 1, Current = legacy, CurrentPresetId = "user-one",
                Presets = [new("user-one", "My custom name", false, legacy),
                    new("user-two", "Second", false, legacy with { FocusedPanelId = "preview" })]
            };
            var path = Path.Combine(directory, "layouts.json");
            File.WriteAllText(path, JsonSerializer.Serialize(file));
            var store = new WorkspaceLayoutStore(directory);
            var restored = store.Load();
            Assert.Null(store.LoadError);
            Assert.Null(store.DiagnosticPath);
            Assert.Equal(WorkspaceLayoutSnapshot.CURRENT_VERSION, restored.Version);
            Assert.Equal(file.CurrentPresetId, restored.CurrentPresetId);
            Assert.Equal(JsonSerializer.Serialize(legacy.Main), JsonSerializer.Serialize(restored.Current.Main));
            Assert.Equal(JsonSerializer.Serialize(legacy.Floating), JsonSerializer.Serialize(restored.Current.Floating));
            Assert.Equal<string>(["export", "log", "subtitleDetails", "masks", "assets", "drawingTools", "effectPresets", "videoInfo", "speechAnalysis"], restored.Current.HiddenPanelIds);
            Assert.Equal("effects", restored.Current.FocusedPanelId);
            Assert.Equal(file.Presets.Select(preset => preset.Name), restored.Presets.Select(preset => preset.Name));
            Assert.All(restored.Presets, preset =>
            {
                Assert.Contains("log", preset.Layout.HiddenPanelIds);
                WorkspaceLayoutValidator.Validate(preset.Layout);
            });
            await store.SaveAsync(restored);
            Assert.Equal(WorkspaceLayoutStore.Fingerprint(restored.Current), WorkspaceLayoutStore.Fingerprint(store.Load().Current));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void VersionThreeCustomDockLayoutAddsMasksHiddenWithoutChangingExistingTopologyOrBounds()
    {
        var legacy = new WorkspaceLayoutSnapshot
        {
            Version = 3,
            Main = WorkspaceLayoutPresets.Tabs(1, "preview", "timeline", "styles", "subtitles"),
            Floating = [new() { X = -300, Y = 80, Width = 700, Height = 500, Scaling = 2,
                Content = WorkspaceLayoutPresets.Tabs(1, "effects", "export") }],
            HiddenPanelIds = ["log", "subtitleDetails"], FocusedPanelId = "effects"
        };
        var file = new WorkspaceLayoutFile { Version = 3, Current = legacy, CurrentPresetId = "personal",
            Presets = [new("personal", "布局 123", false, legacy)] };
        var restored = WorkspaceLayoutMigration.Upgrade(file);
        Assert.Equal(WorkspaceLayoutSnapshot.CURRENT_VERSION, restored.Version);
        Assert.Equal(JsonSerializer.Serialize(legacy.Main), JsonSerializer.Serialize(restored.Current.Main));
        Assert.Equal(JsonSerializer.Serialize(legacy.Floating), JsonSerializer.Serialize(restored.Current.Floating));
        Assert.Equal<string>(["log", "subtitleDetails", "masks", "assets", "drawingTools", "effectPresets", "videoInfo", "speechAnalysis"], restored.Current.HiddenPanelIds);
        Assert.Equal("effects", restored.Current.FocusedPanelId);
        Assert.Equal("布局 123", Assert.Single(restored.Presets).Name);
        WorkspaceLayoutValidator.Validate(restored.Current);
        Assert.Contains("masks", restored.Presets[0].Layout.HiddenPanelIds);
    }

    [Fact]
    public void VersionFourCustomLayoutKeepsItsDockingAndAddsHiddenAssetsAndDrawingTools()
    {
        var legacy = new WorkspaceLayoutSnapshot
        {
            Version = 4,
            Main = WorkspaceLayoutPresets.Tabs(1, "preview", "timeline", "styles", "subtitles", "masks"),
            Floating = [new() { X = -300, Y = 80, Width = 700, Height = 500, Scaling = 2,
                Content = WorkspaceLayoutPresets.Tabs(1, "effects", "export") }],
            HiddenPanelIds = ["log", "subtitleDetails"], FocusedPanelId = "masks"
        };
        var restored = WorkspaceLayoutMigration.Upgrade(new() { Version = 4, Current = legacy, CurrentPresetId = "personal",
            Presets = [new("personal", "Personal", false, legacy)] });
        Assert.Same(legacy.Main, restored.Current.Main);
        Assert.Same(legacy.Floating, restored.Current.Floating);
        Assert.Equal<string>(["log", "subtitleDetails", "assets", "drawingTools", "effectPresets", "videoInfo", "speechAnalysis"], restored.Current.HiddenPanelIds);
        Assert.Equal("masks", restored.Current.FocusedPanelId);
        WorkspaceLayoutValidator.Validate(restored.Current);
        WorkspaceLayoutValidator.Validate(restored.Presets[0].Layout);
    }

    [Fact]
    public void InvalidLegacyPanelSetsAreRejected()
    {
        var missing = new WorkspaceLayoutSnapshot { Version = 1, Main = WorkspaceLayoutPresets.Tabs(1, "preview") };
        Assert.Throws<InvalidDataException>(() => WorkspaceLayoutMigration.Upgrade(new() { Version = 1, Current = missing }));
    }
}
