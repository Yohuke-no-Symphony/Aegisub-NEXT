using System.Text;
using System.Text.Json.Nodes;
using AegiNext.Application.Presets;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Tests;

/// <summary>Verify the stable preset identity of the subtitle clip and the lossless migration of the old project.</summary>
public sealed class StableSubtitleStyleIdentityTests
{
    /// <summary>The preset preparation and application of the saved stable identity are the same. The selected subtitle remains in its original state.</summary>
    [Fact]
    public async Task PreparationAndApplicationCarryThePresetIdInOneUndoableTransaction()
    {
        using var directory = new TemporaryProjectDirectory();
        var editor = new ProjectEditor();
        var selected = editor.AddSubtitle(new(0), new(2), "selected");
        var excluded = editor.AddSubtitle(new(2), new(4), "excluded");
        var before = editor.Snapshot;
        var preset = new SubtitleStylePreset(Guid.NewGuid(), "Dialogue", new());

        var prepared = await SubtitleStylePresetService.PrepareAsync(preset, before, directory.Path);
        var result = await SubtitleStylePresetService.ApplyAsync(preset, before, directory.Path, [selected]);
        var changes = 0;
        editor.Changed += (_, _) => changes++;
        editor.Apply("Apply style", _ => result);

        Assert.Equal(preset.Id, prepared.StylePresetId);
        Assert.Equal(preset.Id, result.Subtitles.Single(line => line.Id == selected).StylePresetId);
        Assert.Same(before.Subtitles.Single(line => line.Id == excluded), result.Subtitles.Single(line => line.Id == excluded));
        Assert.Equal(1, changes);
        Assert.True(editor.Undo());
        Assert.Same(before, editor.Snapshot);
        Assert.True(editor.Redo());
        Assert.Same(result, editor.Snapshot);
    }

    /// <summary>The same appearance and name cannot prevent the error in preset identity of existing subtitles from remaining unchanged.</summary>
    [Fact]
    public void UpdatingExistingTrackStylesRepairsIdentityWithoutChangingVisuals()
    {
        var editor = new ProjectEditor();
        var presetId = Guid.NewGuid();
        editor.SetSubtitleTrackStyle(ProjectTrack.DEFAULT_TRACK_ID, presetId, "Dialogue", new());
        var id = editor.AddSubtitle(new(0), new(2), "test");
        editor.UpdateSubtitle(id, line => line with { StylePresetId = Guid.NewGuid() });
        var before = editor.Snapshot;

        editor.SetSubtitleTrackStyle(ProjectTrack.DEFAULT_TRACK_ID, presetId, "Dialogue", new(), updateExisting: true);

        Assert.Equal(presetId, Assert.Single(editor.Snapshot.Subtitles).StylePresetId);
        Assert.Equal(before.Subtitles[0].Style, editor.Snapshot.Subtitles[0].Style);
        Assert.Equal(before.Layers, editor.Snapshot.Layers);
        Assert.True(editor.Undo());
        Assert.Same(before, editor.Snapshot);
    }

    /// <summary>The default value only applies to new clips with automatic style enabled; after disabling this feature, the entered backup identity will remain intact.</summary>
    [Fact]
    public void ClipCreationInheritsEnabledTrackIdentityAndOtherwisePreservesPreparedFallback()
    {
        var editor = new ProjectEditor();
        var defaultId = Guid.NewGuid();
        var fallbackId = Guid.NewGuid();
        editor.SetSubtitleTrackStyle(ProjectTrack.DEFAULT_TRACK_ID, defaultId, "Default style", new());
        var first = new SubtitleLine { Start = new(0), End = new(2), StyleName = "Fallback", StylePresetId = fallbackId };
        editor.AddSubtitles([first], ProjectTrack.DEFAULT_TRACK_ID);
        Assert.Equal(defaultId, editor.Snapshot.Subtitles[0].StylePresetId);

        editor.SetSubtitleTrackAutoApplyStyle(ProjectTrack.DEFAULT_TRACK_ID, false);
        var second = first with { Id = Guid.NewGuid(), Start = new(2), End = new(4) };
        editor.AddSubtitles([second], ProjectTrack.DEFAULT_TRACK_ID);

        Assert.Equal(fallbackId, editor.Snapshot.Subtitles[1].StylePresetId);
        Assert.Equal("Fallback", editor.Snapshot.Subtitles[1].StyleName);
    }

    /// <summary>The clipboard and the ability to merge clips continue the same style of identification; merging still uses the basic style of the first sentence.</summary>
    [Fact]
    public void ClipboardSplitAndMergePreserveTheEstablishedStyleIdentity()
    {
        var editor = new ProjectEditor();
        var presetId = Guid.NewGuid();
        var id = editor.AddSubtitle(new(0), new(4), "abcd");
        editor.UpdateSubtitle(id, line => line with { StylePresetId = presetId });
        var content = ProjectEditingOperations.CaptureClips(editor.Snapshot, [id], id);
        var pasted = ProjectEditingOperations.PasteClips(editor.Snapshot, content, new(10));
        Assert.Equal(presetId, pasted.Document.Subtitles.Single(line => line.Id != id).StylePresetId);

        var split = ProjectEditingOperations.SplitSubtitle(editor.Snapshot, id, new(2), 2);
        Assert.All(split.Subtitles, line => Assert.Equal(presetId, line.StylePresetId));
        var second = split.Subtitles[1];
        var changed = split with { Subtitles = split.Subtitles.SetItem(1, second with { StylePresetId = Guid.NewGuid() }) };
        var merged = ProjectEditingOperations.MergeSubtitles(changed, id, second.Id);
        Assert.Equal(presetId, Assert.Single(merged.Subtitles).StylePresetId);
    }

    /// <summary>Old projects do not guess the identity of historical clips based on the default style of the current track, nor do they change the precise clock.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void LegacyProjectsGainNoGuessedIdentityAndKeepRationalTimes(int version)
    {
        var editor = new ProjectEditor();
        editor.SetSubtitleTrackStyle(ProjectTrack.DEFAULT_TRACK_ID, Guid.NewGuid(), "Dialogue", new());
        editor.AddSubtitle(new(1001, 30000), new(2002, 30000), "legacy");
        var original = editor.Snapshot;
        var json = JsonNode.Parse(ProjectStore.Serialize(original))!.AsObject();
        json["version"] = version;
        LegacySubtitleMarginsJsonFixture.DowngradeProject(json);
        json["subtitles"]![0]!.AsObject().Remove("stylePresetId");

        var restored = ProjectStore.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString()));

        Assert.Equal(ProjectDocument.CURRENT_VERSION, restored.Version);
        Assert.Null(Assert.Single(restored.Subtitles).StylePresetId);
        Assert.Equal(original.Subtitles[0].Start, restored.Subtitles[0].Start);
        Assert.Equal(original.Subtitles[0].End, restored.Subtitles[0].End);
        var expected = original with
        {
            Subtitles = original.Subtitles.SetItem(0, original.Subtitles[0] with { StylePresetId = null })
        };
        Assert.Equal(ProjectStore.Serialize(expected), ProjectStore.Serialize(restored));
        Assert.Equal(version, json["version"]!.GetValue<int>());
    }

    /// <summary>The current project can save identities that do not exist in the local global database, and allows optional identity fields to be missing.</summary>
    [Fact]
    public void VersionSevenRoundTripsStableIdentityAndAllowsAnUnboundClip()
    {
        var editor = new ProjectEditor();
        var id = editor.AddSubtitle(new(0), new(2), "test");
        var presetId = Guid.NewGuid();
        editor.UpdateSubtitle(id, line => line with { StylePresetId = presetId });
        var bytes = ProjectStore.Serialize(editor.Snapshot);
        var restored = ProjectStore.Deserialize(bytes);
        Assert.Equal(ProjectDocument.CURRENT_VERSION, restored.Version);
        Assert.Equal(presetId, Assert.Single(restored.Subtitles).StylePresetId);
        Assert.Equal(bytes, ProjectStore.Serialize(restored));

        var json = JsonNode.Parse(bytes)!;
        json["subtitles"]![0]!.AsObject().Remove("stylePresetId");
        Assert.Null(ProjectStore.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString())).Subtitles[0].StylePresetId);
    }

    /// <summary>Invalid, empty, and unknown identity fields should not be silently downgraded to unbound states.</summary>
    [Theory]
    [InlineData("\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("\"invalid\"")]
    [InlineData("0")]
    [InlineData("{}")]
    public void MalformedStableIdentityIsRejected(string value)
    {
        var editor = new ProjectEditor();
        editor.AddSubtitle(new(0), new(2), "test");
        var json = JsonNode.Parse(ProjectStore.Serialize(editor.Snapshot))!;
        json["subtitles"]![0]!["stylePresetId"] = JsonNode.Parse(value);
        Assert.Throws<InvalidDataException>(() => ProjectStore.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString())));
    }

    /// <summary>Despite the addition of new optional identities, unknown fields are still rejected.</summary>
    [Fact]
    public void UnknownSubtitleIdentityFieldsRemainStrictlyRejected()
    {
        var editor = new ProjectEditor();
        editor.AddSubtitle(new(0), new(2), "test");
        var json = JsonNode.Parse(ProjectStore.Serialize(editor.Snapshot))!;
        json["subtitles"]![0]!["unknownStylePresetId"] = Guid.NewGuid().ToString();
        Assert.Throws<InvalidDataException>(() => ProjectStore.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString())));
    }
}
