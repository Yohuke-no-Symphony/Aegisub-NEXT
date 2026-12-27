using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Appearance;
using AegiNext.Desktop.Settings.Transfer;

namespace AegiNext.Desktop.Tests;

public sealed class EffectCanvasSettingsTests
{
    [Theory]
    [InlineData(WorkbenchTheme.LIGHT)]
    [InlineData(WorkbenchTheme.DARK)]
    [InlineData(WorkbenchTheme.SYSTEM)]
    public void OldPreferenceFilesAndBackupsGetTheSameDarkCanvasWithoutChangingOtherFields(WorkbenchTheme theme)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var store = new WorkbenchPreferencesStore(directory.Path);
        var original = new WorkbenchPreferences { Theme = theme, AccentColor = "#AC4400", Volume = 0.25f };
        var json = JsonNode.Parse(WorkbenchPreferencesStore.Serialize(original))!.AsObject();
        Assert.True(json.Remove(nameof(WorkbenchPreferences.EffectCanvas)));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(json);
        File.WriteAllBytes(Path.Combine(directory.Path, "preferences.json"), bytes);
        var loaded = store.Load();
        Assert.Null(store.LoadError);
        Assert.Equal(original, loaded);
        Assert.Equal(original, WorkbenchPreferencesStore.Deserialize(bytes));
        Assert.Equal("#141820", loaded.EffectCanvas.BackgroundColor);
        Assert.Equal("#222835", loaded.EffectCanvas.GridColor);
        Assert.True(loaded.EffectCanvas.ShowGrid);
        Assert.Equal(24, loaded.EffectCanvas.GridSpacing);
    }

    [Fact]
    public async Task CanvasPreferencesPersistAndTravelWithPortableSettings()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var store = new WorkbenchPreferencesStore(directory.Path);
        var preferences = new WorkbenchPreferences
        {
            EffectCanvas = new() { BackgroundColor = "#223344", GridColor = "#445566", GridSpacing = 32, ShowGrid = false }
        };
        Assert.NotEqual(new WorkbenchPreferences(), preferences);
        await store.SaveAsync(preferences);
        Assert.Equal(preferences, store.Load());
        var bytes = WorkspaceSettingsTransfer.ExportPreferences(WorkbenchPreferencesStore.Serialize(preferences));
        var restored = WorkspaceSettingsTransfer.RestorePreferences(bytes, new());
        Assert.Equal(preferences, WorkbenchPreferencesStore.Deserialize(restored));
    }

    [Fact]
    public void ApplyIsAtomicAndCancelAndResetKeepTheLastAppliedSettingsUntilConfirmed()
    {
        var committed = new EffectCanvasPreferences();
        var model = new EffectCanvasSettingsViewModel(committed);
        var changes = new List<EffectCanvasPreferences>();
        model.Changed += (_, preferences) => changes.Add(preferences);
        model.BackgroundDraft.HexText = "#112233";
        Assert.True(model.BackgroundDraft.TryCommit());
        model.GridDraft.HexText = "#bad";
        model.GridSpacingText = "32";
        model.ShowGrid = false;
        model.ApplyCommand.Execute(null);
        Assert.Empty(changes);
        Assert.True(model.GridDraft.HasError);
        model.UpdatePreferences(committed);
        model.RefreshLanguage();
        Assert.Equal("#bad", model.GridDraft.HexText);
        model.GridDraft.HexText = "#445566";
        model.ApplyCommand.Execute(null);
        var saved = Assert.Single(changes);
        Assert.Equal("#112233", saved.BackgroundColor);
        Assert.Equal("#445566", saved.GridColor);
        Assert.Equal(32, saved.GridSpacing);
        Assert.False(saved.ShowGrid);
        Assert.False(model.HasChanges);

        model.ResetCommand.Execute(null);
        Assert.True(model.HasChanges);
        Assert.Equal("#141820", model.BackgroundDraft.HexText);
        Assert.True(model.ShowGrid);
        model.CancelCommand.Execute(null);
        Assert.Equal("#112233", model.BackgroundDraft.HexText);
        Assert.False(model.ShowGrid);
        Assert.False(model.HasChanges);
        Assert.Single(changes);
        model.ResetCommand.Execute(null);
        model.ApplyCommand.Execute(null);
        Assert.Equal(2, changes.Count);
        Assert.Equal(committed, changes[1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("2147483648")]
    public void InvalidSpacingSurvivesRefreshAndEscapeRestoresOnlyThatField(string text)
    {
        var model = new EffectCanvasSettingsViewModel(new());
        var count = 0;
        model.Changed += (_, _) => count++;
        model.GridSpacingText = text;
        model.BackgroundDraft.HexText = "#AA9911";
        model.ApplyCommand.Execute(null);
        model.UpdatePreferences(new() { GridSpacing = 40, GridColor = "#AABBCC" });
        model.RefreshLanguage();
        Assert.NotNull(model.Error);
        Assert.Equal(text, model.GridSpacingText);
        Assert.Equal("#AABBCC", model.GridDraft.HexText);
        model.RestoreSpacing();
        Assert.Null(model.Error);
        Assert.Equal("40", model.GridSpacingText);
        Assert.Equal("#AA9911", model.BackgroundDraft.HexText);
        Assert.Equal(0, count);
    }

    [Fact]
    public void InvalidSerializedSettingsAreRejected()
    {
        var preferences = new WorkbenchPreferences();
        Assert.Throws<InvalidDataException>(() => (preferences with { EffectCanvas = null! }).Validate());
        Assert.Throws<InvalidDataException>(() => new EffectCanvasPreferences { BackgroundColor = "blue" }.Validate());
        Assert.Throws<InvalidDataException>(() => new EffectCanvasPreferences { GridColor = "#AABBCC00" }.Validate());
        Assert.Throws<InvalidDataException>(() => new EffectCanvasPreferences { GridSpacing = 0 }.Validate());
    }
}
