using AegiNext.Export;

namespace AegiNext.Export.Tests;

/// <summary>Verify that the output container has compatible default values, encoder capabilities, and proper path authority.</summary>
public sealed class VideoContainerFormatTests
{
    /// <summary>The old parameters for the container that were not specified will still be used by the encoder, following the existing output format.</summary>
    [Theory]
    [InlineData(VideoCodec.Auto, VideoContainerFormat.MP4)]
    [InlineData(VideoCodec.H264, VideoContainerFormat.MP4)]
    [InlineData(VideoCodec.Hevc, VideoContainerFormat.MP4)]
    [InlineData(VideoCodec.Vp8, VideoContainerFormat.MKV)]
    [InlineData(VideoCodec.Vp9, VideoContainerFormat.MKV)]
    [InlineData(VideoCodec.Av1, VideoContainerFormat.MKV)]
    public void AutomaticContainerPreservesCodecDefaults(VideoCodec codec, VideoContainerFormat expected)
    {
        var settings = VideoExportCapabilities.CreateDefaultSettings(codec) with { Container = VideoContainerFormat.AUTO };

        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);

        Assert.Equal(VideoContainerFormat.AUTO, new VideoExportSettings { Codec = codec }.Container);
        Assert.Equal(expected, VideoExportCapabilities.GetDefaultContainer(codec));
        Assert.Equal(expected, VideoExportCapabilities.CreateDefaultSettings(codec).Container);
        Assert.Equal(expected, VideoExportCapabilities.ResolveContainer(settings));
        var projected = VideoExportCapabilities.ProjectPresetToCurrentPlatform(settings);
        Assert.Equal(settings with { Container = expected }, projected);
        Assert.Same(projected, VideoExportCapabilities.ProjectPresetToCurrentPlatform(projected));
        Assert.Equal(VideoExportCapabilities.Get(codec).Extensions,
            VideoExportCapabilities.GetContainers(codec).Select(VideoExportCapabilities.GetExtension));
    }

    /// <summary>The extension parsing ignores case sensitivity and maintains consistent container mappings.</summary>
    [Theory]
    [InlineData(VideoContainerFormat.MP4, ".mp4")]
    [InlineData(VideoContainerFormat.MKV, ".mkv")]
    [InlineData(VideoContainerFormat.WEBM, ".webm")]
    public void ExplicitContainersRoundTripThroughExtensions(VideoContainerFormat container, string extension)
    {
        Assert.Equal(extension, VideoExportCapabilities.GetExtension(container));
        Assert.Equal(container, VideoExportCapabilities.GetContainer(extension));
        Assert.Equal(container, VideoExportCapabilities.GetContainer(extension.ToUpperInvariant()));
    }

    /// <summary>Incompatible containers, unknown enumerations, and WebM AAC are rejected before execution and preset saving.</summary>
    [Theory]
    [InlineData(VideoCodec.H264, VideoContainerFormat.WEBM, AudioExportMode.Copy)]
    [InlineData(VideoCodec.Vp8, VideoContainerFormat.MP4, AudioExportMode.None)]
    [InlineData(VideoCodec.Vp9, VideoContainerFormat.WEBM, AudioExportMode.Aac)]
    [InlineData(VideoCodec.H264, (VideoContainerFormat)99, AudioExportMode.Copy)]
    public void InvalidContainerCombinationsAreRejected(VideoCodec codec, VideoContainerFormat container, AudioExportMode audio)
    {
        var settings = VideoExportCapabilities.CreateDefaultSettings(codec) with { Container = container, AudioMode = audio };

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(settings));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
    }

    /// <summary>WebM copies without source information can be saved directly, as long as they contain Opus format and no audio content.</summary>
    [Theory]
    [InlineData(AudioExportMode.Copy)]
    [InlineData(AudioExportMode.Opus)]
    [InlineData(AudioExportMode.None)]
    public void WebmAcceptsAudioModesThatDoNotRequireSourceInspection(AudioExportMode audio)
    {
        var settings = VideoExportCapabilities.CreateDefaultSettings(VideoCodec.Vp9) with
        {
            Container = VideoContainerFormat.WEBM,
            AudioMode = audio
        };

        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);
    }

    /// <summary>Automatic formatting cannot generate suffixes directly. Unknown extensions and enumerated values are not downgraded to default values.</summary>
    [Fact]
    public void InvalidContainerConversionsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoExportCapabilities.GetExtension(VideoContainerFormat.AUTO));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoExportCapabilities.GetExtension((VideoContainerFormat)99));
        Assert.Throws<ArgumentException>(() => VideoExportCapabilities.GetContainer(".avi"));
        Assert.Throws<ArgumentException>(() => VideoExportCapabilities.GetContainer(string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoExportCapabilities.GetDefaultContainer((VideoCodec)99));
        Assert.Throws<ArgumentNullException>(() => VideoExportCapabilities.ResolveContainer(null!));
    }

    /// <summary>The application configuration retains the actual output path. During reverse capture, the path suffix is used as the reference.</summary>
    [Theory]
    [InlineData(".mp4", VideoContainerFormat.MP4)]
    [InlineData(".MKV", VideoContainerFormat.MKV)]
    [InlineData(".webm", VideoContainerFormat.WEBM)]
    public void RequestOutputPathRemainsTheActualContainerAuthority(string extension, VideoContainerFormat expected)
    {
        var request = new VideoExportRequest(new(), Path.GetTempPath(), Path.Combine(Path.GetTempPath(), "output" + extension));
        var settings = VideoExportCapabilities.CreateDefaultSettings(VideoCodec.Vp9) with { Container = VideoContainerFormat.MP4 };

        var changed = request.WithSettings(settings);

        Assert.Equal(request.OutputPath, changed.OutputPath);
        Assert.Equal(settings with { Container = expected }, changed.ToSettings());
        Assert.Equal(VideoContainerFormat.MP4, settings.Container);
    }
}
