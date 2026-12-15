using System.Text.Json.Nodes;
using AegiNext.Export;
using AegiNext.Export.Presets;
using Utf8Encoding = System.Text.Encoding;

namespace AegiNext.Export.Tests.Presets;

/// <summary>Verify the upgrade of the old rendered video export preset to the v3 contract with specific output containers.</summary>
public sealed class VideoExportPresetMigrationTests
{
    /// <summary>When v1 and v2 lack formatting, use the default values of the encoder. Identity and inactive parameters remain unchanged.</summary>
    [Theory]
    [InlineData(1, VideoCodec.Auto, VideoContainerFormat.MP4)]
    [InlineData(1, VideoCodec.H264, VideoContainerFormat.MP4)]
    [InlineData(1, VideoCodec.Hevc, VideoContainerFormat.MP4)]
    [InlineData(2, VideoCodec.Auto, VideoContainerFormat.MP4)]
    [InlineData(2, VideoCodec.H264, VideoContainerFormat.MP4)]
    [InlineData(2, VideoCodec.Hevc, VideoContainerFormat.MP4)]
    [InlineData(2, VideoCodec.Vp8, VideoContainerFormat.MKV)]
    [InlineData(2, VideoCodec.Vp9, VideoContainerFormat.MKV)]
    [InlineData(2, VideoCodec.Av1, VideoContainerFormat.MKV)]
    public void LegacyPresetsGainCodecDefaultsWithoutLosingParameters(int version, VideoCodec codec, VideoContainerFormat expected)
    {
        var preset = new VideoExportPreset(Guid.NewGuid(), "Legacy 字幕", VideoExportCapabilities.CreateDefaultSettings(codec) with
        {
            Quality = 27,
            VideoBitrate = 12345678,
            AudioBitrate = 96000
        });
        var document = LegacyDocument(preset, version);

        var migrated = VideoExportPresetStore.Deserialize(Utf8Encoding.UTF8.GetBytes(document.ToJsonString()));

        Assert.Equal(3, migrated.Version);
        Assert.Equal(preset with { Settings = preset.Settings with { Container = expected } }, Assert.Single(migrated.Presets));
        var saved = JsonNode.Parse(VideoExportPresetStore.Serialize(migrated))!.AsObject();
        Assert.Equal(expected.ToString(), saved["presets"]![0]!["settings"]!["container"]!.GetValue<string>());
        Assert.Null(saved["presets"]![0]!["settings"]!["crf"]);
    }

    /// <summary>The migration only fixes the format, and cannot compensate for the absence, unknown, or invalid fields present in the old documents.</summary>
    [Theory]
    [InlineData(1, "preset")]
    [InlineData(1, "codec")]
    [InlineData(2, "quality")]
    [InlineData(2, "audioMode")]
    public void MigrationDoesNotRestoreOtherMissingFields(int version, string field)
    {
        var document = LegacyDocument(new(Guid.NewGuid(), "Legacy", new()), version);
        document["presets"]![0]!["settings"]!.AsObject().Remove(field);

        Assert.Throws<InvalidDataException>(() => VideoExportPresetStore.Deserialize(Utf8Encoding.UTF8.GetBytes(document.ToJsonString())));
    }

    /// <summary>The upgrade of old documents still refuses to handle unknown fields, integer enumerations, and duplicate fields.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void LegacyMigrationRetainsStrictFieldValidation(int version)
    {
        var document = LegacyDocument(new(Guid.NewGuid(), "Legacy", new()), version);
        var settings = document["presets"]![0]!["settings"]!.AsObject();
        settings["unknown"] = true;
        Assert.Throws<InvalidDataException>(() => VideoExportPresetStore.Deserialize(Utf8Encoding.UTF8.GetBytes(document.ToJsonString())));
        settings.Remove("unknown");
        settings["codec"] = 0;
        Assert.Throws<InvalidDataException>(() => VideoExportPresetStore.Deserialize(Utf8Encoding.UTF8.GetBytes(document.ToJsonString())));
        settings["codec"] = "Auto";
        var duplicate = document.ToJsonString().Replace("\"preset\":\"medium\"",
            "\"preset\":\"medium\",\"preset\":\"slow\"", StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => VideoExportPresetStore.Deserialize(Utf8Encoding.UTF8.GetBytes(duplicate)));
    }

    /// <summary>The new container will perform full round-trip operations at v3. There is no need to change the automatic compatibility settings or make any explicit choices.</summary>
    [Theory]
    [InlineData(VideoContainerFormat.AUTO)]
    [InlineData(VideoContainerFormat.MP4)]
    [InlineData(VideoContainerFormat.MKV)]
    [InlineData(VideoContainerFormat.WEBM)]
    public void CurrentPresetsRoundTripEveryDefinedContainer(VideoContainerFormat container)
    {
        var preset = new VideoExportPreset(Guid.NewGuid(), "Portable", VideoExportCapabilities.CreateDefaultSettings(VideoCodec.Vp9) with
        {
            Container = container,
            AudioMode = AudioExportMode.Opus
        });

        var serialized = VideoExportPresetStore.Serialize(new() { Presets = [preset] });

        Assert.Equal(preset, Assert.Single(VideoExportPresetStore.Deserialize(serialized).Presets));
    }

    private static JsonObject LegacyDocument(VideoExportPreset preset, int version)
    {
        var document = JsonNode.Parse(VideoExportPresetStore.Serialize(new() { Presets = [preset] }))!.AsObject();
        document["version"] = version;
        var settings = document["presets"]![0]!["settings"]!.AsObject();
        settings.Remove("container");
        if (version == 1)
        {
            settings["crf"] = settings["quality"]!.DeepClone();
            settings.Remove("quality");
        }

        return document;
    }
}
