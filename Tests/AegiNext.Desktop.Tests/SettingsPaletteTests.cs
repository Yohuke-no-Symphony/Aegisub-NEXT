using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Colors;
using AegiNext.Desktop.Settings.Transfer;
using AegiNext.Desktop.Tests.Settings.Transfer;

namespace AegiNext.Desktop.Tests;

public sealed class SettingsPaletteTests
{
    [Fact]
    public void OlderInterfacePalettesGainOnlyTheMissingSectionBackground()
    {
        var expected = new WorkbenchPreferences
        {
            LightPalette = InterfacePalette.Light with { Surface = "#FAF4EE" },
            DarkPalette = InterfacePalette.Dark with { Muted = "#90A0B0" }
        };
        var json = JsonNode.Parse(WorkbenchPreferencesStore.Serialize(expected))!.AsObject();
        foreach (var name in new[] { nameof(WorkbenchPreferences.LightPalette), nameof(WorkbenchPreferences.DarkPalette) })
        {
            Assert.True(json[name]!.AsObject().Remove(nameof(InterfacePalette.SectionBackground)));
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(json);
        using var directory = new TemporaryWorkbenchDirectory();
        using var store = new WorkbenchPreferencesStore(directory.Path);
        File.WriteAllBytes(Path.Combine(directory.Path, "preferences.json"), bytes);
        Assert.Equal(expected, store.Load());
        Assert.Null(store.LoadError);
        Assert.Equal(expected, WorkbenchPreferencesStore.Deserialize(bytes));

        json[nameof(WorkbenchPreferences.LightPalette)]![nameof(InterfacePalette.SectionBackground)] = "#112233";
        var partial = WorkbenchPreferencesStore.Deserialize(JsonSerializer.SerializeToUtf8Bytes(json));
        Assert.Equal(expected with { LightPalette = expected.LightPalette with { SectionBackground = "#112233" } }, partial);
        json[nameof(WorkbenchPreferences.DarkPalette)]![nameof(InterfacePalette.SectionBackground)] = "#11223380";
        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize(JsonSerializer.SerializeToUtf8Bytes(json)));
    }

    [Fact]
    public async Task RestoringDefaultColorsCommitsOnlyTheSelectedThemeOnceAndClearsInvalidDrafts()
    {
        var original = new WorkbenchPreferences
        {
            AccentColor = "#B54880",
            LightPalette = InterfacePalette.Light with { Background = "#FAF4EE" },
            DarkPalette = InterfacePalette.Dark with { Muted = "#90A0B0" },
            AudioGraph = AudioGraphPalettes.Get(2)
        };
        var model = new ColorsSettingsViewModel(original);
        model.AccentDraft.HexText = "#bad";
        model.HighDraft.HexText = "#bad";
        Assert.False(model.AccentDraft.TryCommit());
        Assert.False(model.HighDraft.TryCommit());
        var changes = new List<SettingsColorsChangedEventArgs>();
        model.Changed += (_, args) => changes.Add(args);
        await model.ResetColorsCommand.ExecuteAsync(null);
        Assert.Empty(changes);
        Assert.Equal("#bad", model.AccentDraft.HexText);
        model.ConfirmResetAsync = _ => Task.FromResult(true);
        await model.ResetColorsCommand.ExecuteAsync(null);
        var value = Assert.Single(changes);
        var defaults = new WorkbenchPreferences();
        Assert.Equal(defaults.AccentColor, value.AccentColor);
        Assert.Equal(original.LightPalette, value.ApplyTo(original).LightPalette);
        Assert.Equal(defaults.DarkPalette, value.ApplyTo(original).DarkPalette);
        Assert.Equal(defaults.AudioGraph, value.AudioGraph);
        Assert.False(model.AccentDraft.HasError);
        Assert.False(model.HighDraft.HasError);
        Assert.False(model.AccentDraft.IsDirty);
        Assert.False(model.HighDraft.IsDirty);
        Assert.Equal(0, model.SchemeIndex);
    }

    [Theory]
    [InlineData(WorkbenchTheme.LIGHT, false, true)]
    [InlineData(WorkbenchTheme.DARK, true, false)]
    [InlineData(WorkbenchTheme.SYSTEM, true, true)]
    [InlineData(WorkbenchTheme.SYSTEM, false, false)]
    public void LegacySharedColorsMigrateOnlyToTheEffectiveTheme(WorkbenchTheme theme, bool systemIsLight, bool light)
    {
        var old = new WorkbenchPreferences
        {
            Theme = theme,
            AccentColor = "#443322",
            LightPalette = InterfacePalette.Light with { Surface = "#FAF4EE" },
            DarkPalette = InterfacePalette.Dark with { Surface = "#223344" },
            AudioGraph = new() { AdaptToTheme = false, Waveform = "#11223380" },
            TimelineClips = new() { AdaptToTheme = false, StartLine = "#55229980" },
            TimelineGrid = new() { TrackSeparator = "#AABBCC44" }
        };
        var bytes = LegacyColors(old);
        using var directory = new TemporaryWorkbenchDirectory();
        using var store = new WorkbenchPreferencesStore(directory.Path);
        var path = Path.Combine(directory.Path, "preferences.json");
        File.WriteAllBytes(path, bytes);
        var loaded = store.Load(systemIsLight);
        Assert.Null(store.LoadError);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(loaded, WorkbenchPreferencesStore.Deserialize(bytes, systemIsLight: systemIsLight));
        var defaults = new WorkbenchPreferences();
        Assert.Equal(old.LightPalette, loaded.LightPalette);
        Assert.Equal(old.DarkPalette, loaded.DarkPalette);
        Assert.Equal(light ? old.AccentColor : defaults.LightAccentColor, loaded.LightAccentColor);
        Assert.Equal(light ? old.AudioGraph : defaults.LightAudioGraph, loaded.LightAudioGraph);
        Assert.Equal(light ? old.TimelineClips : defaults.LightTimelineClips, loaded.LightTimelineClips);
        Assert.Equal(light ? old.TimelineGrid : defaults.LightTimelineGrid, loaded.LightTimelineGrid);
        Assert.Equal(light ? defaults.AccentColor : old.AccentColor, loaded.AccentColor);
        Assert.Equal(light ? defaults.AudioGraph : old.AudioGraph, loaded.AudioGraph);
        Assert.Equal(light ? defaults.TimelineClips : old.TimelineClips, loaded.TimelineClips);
        Assert.Equal(light ? defaults.TimelineGrid : old.TimelineGrid, loaded.TimelineGrid);
        var saved = WorkbenchPreferencesStore.Serialize(loaded);
        Assert.Equal(loaded, WorkbenchPreferencesStore.Deserialize(saved, systemIsLight: !systemIsLight));
    }

    [Fact]
    public void RestoringLegacySystemColorsKeepsTheThemeChosenAtImport()
    {
        var archive = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        archive["preferences.json"] = WorkspaceSettingsTransfer.ExportPreferences(
            LegacyColors(new() { Theme = WorkbenchTheme.SYSTEM, AccentColor = "#123456" }));
        var legacy = UserSettingsTransferTestData.WriteArchive(archive);
        var imported = UserSettingsBundleStore.Deserialize(legacy, systemIsLight: true);
        Assert.Equal("#123456", imported.Preferences.LightAccentColor);
        Assert.Equal(WorkbenchPreferences.DEFAULT_ACCENT_COLOR, imported.Preferences.AccentColor);
        var pending = UserSettingsBundleStore.Serialize(imported);
        Assert.Equal(imported.Preferences, UserSettingsBundleStore.DeserializeForRestore(pending, systemIsLight: false).Settings.Preferences);
        Assert.Equal(imported.Preferences, UserSettingsBundleStore.DeserializeForRestore(legacy, systemIsLight: true).Settings.Preferences);
    }

    [Fact]
    public void LegacyLightPresetKeepsItsLightStopsAndTheDarkSchemeStartsWithDefaults()
    {
        var bytes = LegacyColors(new() { Theme = WorkbenchTheme.LIGHT, AudioGraph = AudioGraphPalettes.Get(2) });
        var loaded = WorkbenchPreferencesStore.Deserialize(bytes);
        Assert.Equal(AudioGraphPalettes.Resolve(AudioGraphPalettes.Get(2), true), loaded.LightAudioGraph);
        Assert.Equal(new AudioGraphPalette(), loaded.AudioGraph);
        Assert.Equal(2, new ColorsSettingsViewModel(loaded).SchemeIndex);
    }

    [Fact]
    public void LightColorPreferencesParticipateInValidationAndEquality()
    {
        var original = new WorkbenchPreferences();
        Assert.NotEqual(original, original with { LightAccentColor = "#123456" });
        Assert.NotEqual(original, original with { LightAudioGraph = new() });
        Assert.NotEqual(original, original with { LightTimelineClips = new() });
        Assert.NotEqual(original, original with { LightTimelineGrid = new() { TimeGridLine = "#123456" } });
        Assert.Throws<InvalidDataException>(() => (original with { LightAccentColor = "#bad" }).Validate());
        Assert.Throws<InvalidDataException>(() => (original with { LightAudioGraph = new() { High = "#bad" } }).Validate());
        Assert.Throws<InvalidDataException>(() => (original with { LightTimelineClips = new() { StartLine = "#bad" } }).Validate());
        Assert.Throws<InvalidDataException>(() => (original with { LightTimelineGrid = new() { TimeGridLine = "#bad" } }).Validate());
    }

    private static byte[] LegacyColors(WorkbenchPreferences preferences)
    {
        var json = JsonNode.Parse(WorkbenchPreferencesStore.Serialize(preferences))!.AsObject();
        Assert.True(json.Remove(nameof(WorkbenchPreferences.LightAccentColor)));
        Assert.True(json.Remove(nameof(WorkbenchPreferences.LightAudioGraph)));
        Assert.True(json.Remove(nameof(WorkbenchPreferences.LightTimelineClips)));
        Assert.True(json.Remove(nameof(WorkbenchPreferences.LightTimelineGrid)));
        return JsonSerializer.SerializeToUtf8Bytes(json);
    }

    [Fact]
    public void PaletteChoicesRetainIdentityThroughLanguageAndAppliedPreferenceRefresh()
    {
        var model = new ColorsSettingsViewModel(new());
        var choices = model.Schemes;
        model.RefreshLanguage();
        Assert.Same(choices, model.Schemes);
        model.SchemeIndex = 1;
        model.UpdatePreferences(new() { AudioGraph = model.AudioGraph });
        Assert.Same(choices, model.Schemes);
        model.SchemeIndex = 0;
        Assert.Equal(new AudioGraphPalette(), model.AudioGraph);
        model.SchemeIndex = 1;
        model.SchemeIndex = AudioGraphPalettes.CUSTOM_INDEX;
        Assert.Equal(AudioGraphPalettes.CUSTOM_INDEX, model.SchemeIndex);
        Assert.False(model.AudioGraph.AdaptToTheme);
        model.SchemeIndex = 0;
        Assert.Equal(new AudioGraphPalette(), model.AudioGraph);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void BuiltinPalettesAdaptToLightWithoutChangingPreferencesAndCustomColorsStayExact(int index)
    {
        var original = AudioGraphPalettes.Get(index);
        Assert.Same(original, AudioGraphPalettes.Resolve(original, false));
        var light = AudioGraphPalettes.Resolve(original, true);
        light.Validate();
        var colors = AudioGraphColorRamp.Create(light);
        Assert.True(colors[0].R + colors[0].G + colors[0].B > 700);
        Assert.True(colors[255].R + colors[255].G + colors[255].B < 400);
        Assert.Equal(AudioGraphPalettes.Get(index), original);
        var custom = original with { AdaptToTheme = false };
        Assert.Same(custom, AudioGraphPalettes.Resolve(custom, true));
        Assert.Equal(custom, JsonSerializer.Deserialize<AudioGraphPalette>(JsonSerializer.Serialize(custom)));
    }

    [Fact]
    public async Task PersonalPaletteRoundTripsAndOldPreferencesKeepClassicColors()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var store = new WorkbenchPreferencesStore(directory.Path);
        var path = Path.Combine(directory.Path, "preferences.json");
        await File.WriteAllTextAsync(path, """{"Version":1,"Language":"zh-CN","AccentColor":"#C54885"}""");
        var previous = store.Load();
        Assert.Null(store.LoadError);
        Assert.Equal(new AudioGraphPalette(), previous.AudioGraph);
        Assert.Equal(InterfacePalette.Light, previous.LightPalette);
        Assert.Equal(InterfacePalette.Dark, previous.DarkPalette);
        var expected = previous with
        {
            LightPalette = previous.LightPalette with { Surface = "#FCF6EC" },
            DarkPalette = previous.DarkPalette with { Surface = "#25314A" },
            AudioGraph = AudioGraphPalettes.Get(1) with { Waveform = "#01020380" }
        };
        await store.SaveAsync(expected);
        Assert.Equal(expected, store.Load());
        Assert.Equal(expected, JsonSerializer.Deserialize<WorkbenchPreferences>(JsonSerializer.Serialize(expected)));
        Assert.NotEqual(expected, expected with { LightPalette = previous.LightPalette });
        Assert.NotEqual(expected, expected with { DarkPalette = previous.DarkPalette });
        Assert.NotEqual(expected, expected with { AudioGraph = new() });
        Assert.Single(Directory.GetFiles(directory.Path));
    }

    [Theory]
    [InlineData("#bad")]
    [InlineData("#01020380")]
    [InlineData("#GGFFFF")]
    public void InvalidSpectrumColorCannotBeStored(string value)
    {
        Assert.Throws<InvalidDataException>(() => new WorkbenchPreferences
        {
            AudioGraph = new() { High = value }
        }.Validate());
    }

    [Fact]
    public void PaletteDraftsApplyOnlyTheirCommittedFieldAndKeepInvalidInputOnRefresh()
    {
        var model = new ColorsSettingsViewModel(new());
        var changes = new List<SettingsColorsChangedEventArgs>();
        model.Changed += (_, args) => changes.Add(args);
        model.LowDraft.HexText = "#bad";
        Assert.False(model.LowDraft.TryCommit());
        model.WaveformDraft.HexText = "#01020380";
        Assert.True(model.WaveformDraft.TryCommit());
        var wave = Assert.Single(changes);
        Assert.Equal("#01020380", wave.AudioGraph.Waveform);
        Assert.True(wave.AudioGraph.UseClassicSpectrum);
        model.UpdatePreferences(new() { AudioGraph = wave.AudioGraph, Theme = WorkbenchTheme.DARK });
        model.RefreshLanguage();
        Assert.Equal("#bad", model.LowDraft.HexText);
        Assert.NotNull(model.LowDraft.Error);
        model.SchemeIndex = 1;
        Assert.Single(changes);
        model.LowDraft.Restore("HexText");
        model.SchemeIndex = 1;
        Assert.Equal(AudioGraphPalettes.Get(1), changes[^1].AudioGraph);
        Assert.Equal(2, changes.Count);
        Assert.False(model.LowDraft.IsDirty);
        Assert.False(model.WaveformDraft.IsDirty);
    }

    [Fact]
    public void ClassicRenderingKeepsExistingMapAndCustomRampUsesItsStops()
    {
        var classic = AudioGraphColorRamp.Create(new());
        foreach (var level in new[] { 0, 63, 127, 191, 255 })
        {
            var intensity = level / 255d;
            Assert.Equal((byte)Math.Clamp(18 + Math.Pow(intensity, 3) * 237, 0, 255), classic[level].R);
            Assert.Equal((byte)Math.Clamp(28 + intensity * intensity * 220, 0, 255), classic[level].G);
            Assert.Equal((byte)Math.Clamp(22 + 150 * Math.Sin(intensity * Math.PI), 0, 255), classic[level].B);
        }
        var palette = new AudioGraphPalette { UseClassicSpectrum = false, Low = "#000000", Mid = "#80A0C0", High = "#FFFFFF" };
        var ramp = AudioGraphColorRamp.Create(palette);
        Assert.Equal(0, ramp[0].R);
        Assert.InRange(ramp[128].G, 159, 161);
        Assert.Equal(255, ramp[255].R);
        Assert.All(ramp, color => Assert.Equal(255, color.A));
    }
}
