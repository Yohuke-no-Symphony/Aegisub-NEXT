using AegiNext.Application.Presets;
using AegiNext.Desktop.EffectLibrary.ExportPresets;
using AegiNext.Export;
using AegiNext.Export.Presets;

namespace AegiNext.Desktop.Tests.Settings;

/// <summary>Verify the rendered video export, save the draft in the draft state, select items in batches, and exit the protection mode.</summary>
[Collection("Workspace session")]
public sealed class ExportSettingsTests
{
    /// <summary>Edit and rename the file. Keep using the original identity, and persist all activities as well as parameters.</summary>
    [Fact]
    public async Task SavingEditedPresetPreservesIdentityAndPersistsCompleteSettings()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "effect-library"));
        using var library = new VideoExportPresetLibrary(repository);
        var stored = new VideoExportPreset(Guid.NewGuid(), "Original", new());
        await library.UpsertAsync(stored);
        var model = new ExportSettingsViewModel();
        model.UpdatePresets(library.Snapshot.Presets);
        var settings = CreateSettings();
        model.ApplySettings(settings);
        model.Name = "  Renamed 字幕  ";
        model.SaveDraftAsync = async preset =>
        {
            await library.UpsertAsync(preset);
            model.UpdatePresets(library.Snapshot.Presets, preset.Id);
            return true;
        };

        Assert.True(await model.SavePendingAsync());

        using var reloaded = new EffectLibraryRepository(repository.DirectoryPath);
        await reloaded.LoadAsync();
        var saved = Assert.Single(reloaded.Snapshot.ExportPresets.Presets);
        Assert.Equal(stored.Id, saved.Id);
        Assert.Equal("Renamed 字幕", saved.Name);
        Assert.Equal(VideoExportCapabilities.ProjectPresetToCurrentPlatform(settings), saved.Settings);
        Assert.Equal(saved, model.SelectedPreset);
        Assert.Equal(saved, model.Draft);
        Assert.False(model.IsDirty);
        Assert.Null(model.Error);
    }

    /// <summary>Just modifying the output format also notifies the unsaved state, and the complete preset is persisted with the original identity.</summary>
    [Fact]
    public async Task ChangingOnlyContainerNotifiesDirtyAndPersistsTheSelectedFormat()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "effect-library"));
        using var library = new VideoExportPresetLibrary(repository);
        var original = new VideoExportPreset(Guid.NewGuid(), "Container only", new()
        {
            Container = VideoContainerFormat.MP4
        });
        await library.UpsertAsync(original);
        var model = new ExportSettingsViewModel();
        model.UpdatePresets(library.Snapshot.Presets);
        var dirtyNotified = false;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.IsDirty))
            {
                dirtyNotified |= model.IsDirty;
            }
        };
        model.SaveDraftAsync = async preset =>
        {
            await library.UpsertAsync(preset);
            model.UpdatePresets(library.Snapshot.Presets, preset.Id);
            return true;
        };

        model.SelectedContainer = VideoContainerFormat.MKV;

        Assert.True(model.IsDirty);
        Assert.True(dirtyNotified);
        Assert.True(await model.SavePendingAsync());
        using var reloaded = new EffectLibraryRepository(repository.DirectoryPath);
        await reloaded.LoadAsync();
        var saved = Assert.Single(reloaded.Snapshot.ExportPresets.Presets);
        Assert.Equal(original with { Settings = original.Settings with { Container = VideoContainerFormat.MKV } }, saved);
        Assert.Equal(saved.Id, model.SelectedPreset?.Id);
        Assert.False(model.IsDirty);
    }

    /// <summary>Only when the format changes, should the switching of presets still follow the rules of saving, discarding, and canceling.</summary>
    [Theory]
    [InlineData(0, true, 1)]
    [InlineData(1, true, 0)]
    [InlineData(2, false, 0)]
    public async Task ContainerOnlyEditHonorsSaveDiscardAndCancel(int decision, bool expected, int expectedSaves)
    {
        var first = new VideoExportPreset(Guid.NewGuid(), "First", new() { Container = VideoContainerFormat.MP4 });
        var second = new VideoExportPreset(Guid.NewGuid(), "Second", new() { Container = VideoContainerFormat.MP4 });
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([first, second]);
        model.SelectedContainer = VideoContainerFormat.MKV;
        var confirmations = 0;
        var saves = 0;
        VideoExportPreset? committed = null;
        model.ConfirmLeaveAsync = () =>
        {
            confirmations++;
            return Task.FromResult(decision);
        };
        model.SaveDraftAsync = preset =>
        {
            saves++;
            committed = preset;
            model.UpdatePresets([preset, second], preset.Id);
            return Task.FromResult(true);
        };

        Assert.Equal(expected, await model.SelectPresetsAsync(second.Id, [second.Id]));

        Assert.Equal(1, confirmations);
        Assert.Equal(expectedSaves, saves);
        Assert.Equal(expected ? second.Id : first.Id, model.SelectedPreset?.Id);
        Assert.Equal(expected ? VideoContainerFormat.MP4 : VideoContainerFormat.MKV, model.SelectedContainer);
        Assert.Equal(!expected, model.IsDirty);
        if (committed is not null)
        {
            Assert.Equal(first with { Settings = first.Settings with { Container = VideoContainerFormat.MKV } }, committed);
        }
    }

    /// <summary>The preset editor without a source allows saving of WebM audio copies, retaining the right to make decisions during runtime.</summary>
    [Fact]
    public async Task WebMPresetCanSaveCopiedAudioWithoutSourceMetadata()
    {
        var settings = VideoExportCapabilities.CreateDefaultSettings(VideoCodec.Vp9) with
        {
            Container = VideoContainerFormat.MKV,
            AudioMode = AudioExportMode.Copy
        };
        var original = new VideoExportPreset(Guid.NewGuid(), "WebM copy", settings);
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([original]);
        VideoExportPreset? committed = null;
        model.SaveDraftAsync = preset =>
        {
            committed = preset;
            model.UpdatePresets([preset], preset.Id);
            return Task.FromResult(true);
        };

        model.SelectedContainer = VideoContainerFormat.WEBM;

        Assert.True(await model.SavePendingAsync());
        Assert.NotNull(committed);
        Assert.Equal(original.Id, committed.Id);
        Assert.Equal(VideoContainerFormat.WEBM, committed.Settings.Container);
        Assert.Equal(AudioExportMode.Copy, committed.Settings.AudioMode);
        Assert.False(model.IsDirty);
    }

    /// <summary>Modifications with the same name as other presets fail before committing, so the original editing values are retained.</summary>
    [Fact]
    public async Task DuplicateNameRejectsSaveWithoutCallingPersistence()
    {
        var first = new VideoExportPreset(Guid.NewGuid(), "Daily", new());
        var second = new VideoExportPreset(Guid.NewGuid(), "Other", CreateSettings());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([first, second], second.Id);
        var saves = 0;
        model.SaveDraftAsync = _ =>
        {
            saves++;
            return Task.FromResult(true);
        };
        model.Name = "daily";
        model.VideoBitrateText = "18";

        Assert.False(await model.SavePendingAsync());

        Assert.Equal(0, saves);
        Assert.Equal(new[] { first, second }, model.ExportPresets.ToArray());
        Assert.Equal(second.Id, model.Draft?.Id);
        Assert.Equal("daily", model.Name);
        Assert.Equal("18", model.VideoBitrateText);
        Assert.Equal("ExportPresetNameInput", model.InvalidFieldKey);
        Assert.NotNull(model.Error);
        Assert.True(model.IsDirty);
    }

    /// <summary>The invalid activity code rate can be kept in the editable draft. Refreshing the library and the language will not overwrite the original text.</summary>
    [Fact]
    public async Task InvalidActiveInputSurvivesRefreshUntilDiscardRestoresSavedPreset()
    {
        var saved = new VideoExportPreset(Guid.NewGuid(), "Saved", CreateSettings());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([saved]);
        var saves = 0;
        model.SaveDraftAsync = _ =>
        {
            saves++;
            return Task.FromResult(true);
        };
        model.VideoBitrateText = "7e-";

        Assert.False(await model.SavePendingAsync());
        model.UpdatePresets([saved, new(Guid.NewGuid(), "Another", new())]);
        model.RefreshLanguage();

        Assert.Equal(0, saves);
        Assert.Equal(saved.Id, model.SelectedPreset?.Id);
        Assert.Equal("7e-", model.VideoBitrateText);
        Assert.Equal("VideoBitrateInput", model.InvalidFieldKey);
        Assert.True(model.IsDirty);
        model.DiscardDraft();
        Assert.Equal(VideoExportCapabilities.ProjectPresetToCurrentPlatform(saved.Settings), model.CaptureSettings(true));
        Assert.False(model.IsDirty);
        Assert.Null(model.Error);
    }

    /// <summary>When leaving a selected item, save, discard, or deselect it accordingly.</summary>
    [Theory]
    [InlineData(0, true, 1)]
    [InlineData(1, true, 0)]
    [InlineData(2, false, 0)]
    public async Task DirtySelectionHonorsSaveDiscardAndCancel(int decision, bool expected, int expectedSaves)
    {
        var first = new VideoExportPreset(Guid.NewGuid(), "First", new());
        var second = new VideoExportPreset(Guid.NewGuid(), "Second", CreateSettings());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([first, second]);
        model.Name = "Edited first";
        model.QualityText = "27";
        model.ConfirmLeaveAsync = () => Task.FromResult(decision);
        var saves = 0;
        VideoExportPreset? committed = null;
        model.SaveDraftAsync = preset =>
        {
            saves++;
            committed = preset;
            model.UpdatePresets([preset, second], preset.Id);
            return Task.FromResult(true);
        };

        Assert.Equal(expected, await model.SelectPresetsAsync(second.Id, [second.Id]));

        Assert.Equal(expectedSaves, saves);
        Assert.Equal(expected ? second.Id : first.Id, model.SelectedPreset?.Id);
        Assert.Equal(expected ? "Second" : "Edited first", model.Name);
        if (decision == 0)
        {
            Assert.NotNull(committed);
            Assert.Equal(first.Id, committed.Id);
            Assert.Equal("Edited first", committed.Name);
            Assert.Equal(27, committed.Settings.Quality);
        }
        if (!expected)
        {
            Assert.Equal("27", model.QualityText);
            Assert.True(model.IsDirty);
        }
    }

    /// <summary>Switch to the preset to wait for storage results. If the write fails, keep the original selection and keep the complete draft.</summary>
    [Fact]
    public async Task FailedSaveBeforeSelectionKeepsDraftAndAllowsRetry()
    {
        var first = new VideoExportPreset(Guid.NewGuid(), "First", new());
        var second = new VideoExportPreset(Guid.NewGuid(), "Second", CreateSettings());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([first, second]);
        model.Name = "Changed";
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        model.SaveDraftAsync = _ => result.Task;
        model.ConfirmLeaveAsync = () => Task.FromResult(0);
        var switching = model.SelectPresetsAsync(second.Id, [second.Id]);
        try
        {
            Assert.False(switching.IsCompleted);
            Assert.Equal(first.Id, model.SelectedPreset?.Id);
            Assert.False(model.ImportCommand.CanExecute(null));
            result.TrySetResult(false);
            Assert.False(await switching.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(first.Id, model.SelectedPreset?.Id);
            Assert.Equal("Changed", model.Name);
            Assert.True(model.IsDirty);
            model.SaveDraftAsync = preset =>
            {
                model.UpdatePresets([preset, second], preset.Id);
                return Task.FromResult(true);
            };

            Assert.True(await model.SelectPresetsAsync(second.Id, [second.Id]));
            Assert.Equal("Changed", model.ExportPresets[0].Name);
            Assert.Equal(second.Id, model.SelectedPreset?.Id);
        }
        finally
        {
            result.TrySetResult(false);
            await switching;
        }
    }

    /// <summary>Exporting in bulk only sends the saved, immutable configurations of the selected items. Batch selection is disabled for editing purposes.</summary>
    [Fact]
    public async Task BatchSelectionExportsSavedSnapshotsAndDisablesEditing()
    {
        var values = Enumerable.Range(1, 3).Select(index =>
            new VideoExportPreset(Guid.NewGuid(), $"Preset {index}", CreateSettings() with { VideoBitrate = index * 4000000 }))
            .ToArray();
        var model = new ExportSettingsViewModel();
        model.UpdatePresets(values);
        Assert.True(await model.SelectPresetsAsync(values[0].Id, [values[0].Id, values[2].Id]));
        model.Name = "Ignored editor text";
        model.VideoBitrateText = "invalid";
        VideoExportPreset[]? exported = null;
        model.ExportRequested += (_, args) => exported = args.Presets.ToArray();

        model.ExportCommand.Execute(null);

        Assert.Equal(new[] { values[0], values[2] }, exported);
        Assert.False(model.CanEdit);
        Assert.False(model.SaveCommand.CanExecute(null));
        Assert.True(model.DeleteCommand.CanExecute(null));
        Assert.False(model.DuplicateCommand.CanExecute(null));
        Assert.True(model.ExportCommand.CanExecute(null));
    }

    /// <summary>Copy the saved preset to generate a new identity. No data will be written to the list before saving, and all parameters will be retained.</summary>
    [Fact]
    public async Task DuplicatingPresetCreatesIndependentUnsavedDraftWithCompleteSettings()
    {
        var saved = new VideoExportPreset(Guid.NewGuid(), "Daily", CreateSettings());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([saved]);

        model.DuplicateCommand.Execute(null);
        await model.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(model.Draft);
        Assert.NotEqual(saved.Id, model.Draft.Id);
        Assert.NotEqual(saved.Name, model.Name);
        Assert.Equal(VideoExportCapabilities.ProjectPresetToCurrentPlatform(saved.Settings), model.CaptureSettings(true));
        Assert.Equal(saved, Assert.Single(model.ExportPresets));
        Assert.Empty(model.SelectedIds);
        Assert.True(model.IsDirty);
        var requests = 0;
        model.DeleteRequested += (_, args) =>
        {
            requests++;
            Assert.True(args.IsDraftOnly);
        };
        model.DeleteCommand.Execute(null);
        Assert.Equal(1, requests);
        Assert.NotNull(model.Draft);
        model.DiscardDraft();
        Assert.Null(model.Draft);
        Assert.Equal(saved, Assert.Single(model.ExportPresets));
    }

    /// <summary>When deleting the preset being edited in other windows, the isolated draft is retained. Saving the preset allows you to restore it using your original identity.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemovingEditedPresetFromSharedLibraryPreservesDraftAndCanRestoreItsIdentity(bool valid)
    {
        var editing = new VideoExportPreset(Guid.NewGuid(), "Editing", new());
        var remaining = new VideoExportPreset(Guid.NewGuid(), "Remaining", CreateSettings());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([editing, remaining]);
        model.Name = "Still editing";
        model.QualityText = valid ? "26" : "7e-";

        model.UpdatePresets([remaining]);

        Assert.Equal(editing.Id, model.Draft?.Id);
        Assert.Equal("Still editing", model.Name);
        Assert.Equal(valid ? "26" : "7e-", model.QualityText);
        Assert.True(model.IsDirty);
        Assert.Null(model.SelectedPreset);
        Assert.Empty(model.SelectedIds);
        Assert.Equal(remaining, Assert.Single(model.ExportPresets));
        model.QualityText = "26";
        VideoExportPreset? restored = null;
        model.SaveDraftAsync = preset =>
        {
            restored = preset;
            model.UpdatePresets([remaining, preset], preset.Id);
            return Task.FromResult(true);
        };

        Assert.True(await model.SavePendingAsync());
        Assert.NotNull(restored);
        Assert.Equal(editing.Id, restored.Id);
        Assert.Equal("Still editing", restored.Name);
        Assert.Equal(26, restored.Settings.Quality);
        Assert.Equal(editing.Id, model.SelectedPreset?.Id);
        Assert.False(model.IsDirty);
    }

    /// <summary>The illegal UTF-16 name was rejected due to field errors. No exceptions will be thrown during the database refresh process, and the original values will not be overwritten.</summary>
    [Fact]
    public async Task InvalidUtf16NameRemainsEditableAcrossLibraryRefresh()
    {
        var saved = new VideoExportPreset(Guid.NewGuid(), "Saved", new());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([saved]);
        model.Name = "\uD800";
        var saves = 0;
        model.SaveDraftAsync = _ =>
        {
            saves++;
            return Task.FromResult(true);
        };

        Assert.False(await model.SavePendingAsync());
        model.UpdatePresets([saved, new(Guid.NewGuid(), "Other", CreateSettings())]);

        Assert.Equal(0, saves);
        Assert.Equal("\uD800", model.Name);
        Assert.Equal(saved.Id, model.Draft?.Id);
        Assert.Equal("ExportPresetNameInput", model.InvalidFieldKey);
        Assert.NotNull(model.Error);
        Assert.True(model.IsDirty);
    }

    /// <summary>The names that include the maximum length and surrogate pairs can be copied continuously. The default names generated are valid and do not cause any conflicts.</summary>
    [Fact]
    public async Task DuplicatingMaximumLengthUnicodeNameCreatesUniqueImmediatelySavableNames()
    {
        var saved = new VideoExportPreset(Guid.NewGuid(), new string('A', 126) + "😀", CreateSettings());
        var model = new ExportSettingsViewModel();
        model.UpdatePresets([saved]);
        model.SaveDraftAsync = preset =>
        {
            VideoExportPresetValidator.Validate(preset);
            model.UpdatePresets(model.ExportPresets.Where(value => value.Id != preset.Id).Append(preset), preset.Id);
            return Task.FromResult(true);
        };

        model.DuplicateCommand.Execute(null);
        await model.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));
        var firstName = model.Name;
        Assert.InRange(firstName.Length, 1, 128);
        Assert.True(await model.SavePendingAsync());
        Assert.True(await model.SelectPresetsAsync(saved.Id, [saved.Id]));
        model.DuplicateCommand.Execute(null);
        await model.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.InRange(model.Name.Length, 1, 128);
        Assert.False(string.Equals(firstName, model.Name, StringComparison.OrdinalIgnoreCase));
        Assert.True(await model.SavePendingAsync());
        Assert.Equal(3, model.ExportPresets.Length);
        Assert.All(model.ExportPresets, VideoExportPresetValidator.Validate);
        Assert.False(model.IsDirty);
    }

    /// <summary>The platform projection does not mark the preset as edited, nor does it save it implicitly during refreshes or when the user leaves the system.</summary>
    [Theory]
    [InlineData(VideoCodec.Vp9, VideoRateControlMode.VBR)]
    [InlineData(VideoCodec.Vp9, VideoRateControlMode.CBR)]
    [InlineData(VideoCodec.Av1, VideoRateControlMode.VBR)]
    [InlineData(VideoCodec.Av1, VideoRateControlMode.CBR)]
    public async Task LoadingHardwarePresetProjectsPlatformWithoutDirtyingOrSaving(VideoCodec codec, VideoRateControlMode mode)
    {
        var settings = VideoExportCapabilities.CreateDefaultSettings(codec) with
        {
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = mode,
            VideoBitrate = 12345000
        };
        var original = new VideoExportPreset(Guid.NewGuid(), "Windows GPU", settings);
        var other = new VideoExportPreset(Guid.NewGuid(), "Other", new());
        var model = new ExportSettingsViewModel();
        var saves = 0;
        var confirmations = 0;
        model.SaveDraftAsync = _ =>
        {
            saves++;
            return Task.FromResult(true);
        };
        model.ConfirmLeaveAsync = () =>
        {
            confirmations++;
            return Task.FromResult(2);
        };

        model.UpdatePresets([original, other], original.Id);
        model.RefreshLanguage();
        model.UpdatePresets([original, other]);

        Assert.Equal(OperatingSystem.IsWindows(), model.UseHardwareEncoder);
        Assert.False(model.IsDirty);
        Assert.Same(original, model.Draft);
        Assert.Equal(settings, Assert.Single(model.ExportPresets, value => value.Id == original.Id).Settings);
        Assert.True(await model.SavePendingAsync());
        Assert.True(await model.SelectPresetsAsync(other.Id, [other.Id]));
        Assert.Equal(0, saves);
        Assert.Equal(0, confirmations);

        Assert.True(await model.SelectPresetsAsync(original.Id, [original.Id]));
        model.VideoBitrateText = "18";
        Assert.True(model.IsDirty);
        model.DiscardDraft();
        Assert.False(model.IsDirty);
        Assert.Equal(OperatingSystem.IsWindows(), model.UseHardwareEncoder);
        Assert.Equal(VideoExportCapabilities.ProjectPresetToCurrentPlatform(settings), model.CaptureSettings(true));
    }

    private static VideoExportSettings CreateSettings()
    {
        return new()
        {
            Codec = VideoCodec.Hevc,
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = VideoRateControlMode.CBR,
            Preset = "slower",
            Quality = 17,
            VideoBitrate = 12345678,
            AudioMode = AudioExportMode.Aac,
            AudioBitrate = 256000
        };
    }
}
