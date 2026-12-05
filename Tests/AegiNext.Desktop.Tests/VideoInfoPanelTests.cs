using System.Collections.Immutable;
using AegiNext.Core.Media;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Panels.VideoInfo;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Tests;

public sealed class VideoInfoPanelTests
{
    [Fact]
    public void ShowsTheSelectedSourceStreamAndContainerFactsUntilTheMediaChanges()
    {
        var asset = new MediaAssetInfo
        {
            FormatName = "matroska,webm",
            BitRate = 45_000_000,
            ReportedDuration = new(10),
            Streams =
            [
                new() { Index = 0, CodecType = "video", Video = new() { Width = 16, Height = 16 } },
                new()
                {
                    Index = 3, CodecType = "video", CodecName = "hevc",
                    Disposition = ImmutableDictionary<string, int>.Empty.Add("default", 1),
                    Video = new()
                    {
                        Width = 3840, Height = 2160, BitsPerRawSample = 10, PixelFormat = "yuv420p10le",
                        Color = new() { Transfer = "smpte2084", Primaries = "bt2020" },
                        AverageFrameRate = new(24000, 1001), FrameRate = new(25, 1),
                        MasteringDisplays = [new() { MinLuminance = new(1, 10000), MaxLuminance = new(1000, 1) }],
                        ContentLightLevels = [new() { MaxContentLightLevel = 900, MaxFrameAverageLightLevel = 400 }]
                    }
                }
            ]
        };
        var snapshot = Snapshot(VideoPreviewProbe.Read(asset));
        var panel = new VideoInfoPanelViewModel();
        panel.Refresh(snapshot);

        Assert.Null(panel.EmptyMessage);
        Assert.Equal("source.mkv", Field(panel, "FileName"));
        Assert.Equal("00:00:10.000", Field(panel, "Duration"));
        Assert.Equal("3", Field(panel, "StreamIndex"));
        Assert.Equal("hevc", Field(panel, "Codec"));
        Assert.Equal("3840 × 2160", Field(panel, "Dimensions"));
        Assert.Equal($"{24000m / 1001:0.###} fps (24000/1001)", Field(panel, "FrameRate"));
        Assert.Equal("45 Mb/s", Field(panel, "ContainerBitRate"));
        Assert.Equal(Localization.Get("VideoInfo.NotReported"), Field(panel, "StreamBitRate"));
        Assert.Equal("HDR (PQ)", Field(panel, "DynamicRange"));
        Assert.Equal("1000 cd/m²", Field(panel, "MaxLuminance"));
        Assert.Contains(panel.Sections.SelectMany(section => section.Fields),
            field => field.Label == "MaxFALL" && field.Value == "400 cd/m²");
        var sections = panel.Sections;
        panel.Refresh(snapshot with { Position = new(1) });
        Assert.Same(sections, panel.Sections);

        Assert.Equal(Localization.Get("VideoInfo.NoAudioTracks"), Field(panel, "AudioTracks"));
        panel.Refresh(Snapshot(new(null, null, null, 1)));
        Assert.Null(panel.EmptyMessage);
        Assert.Equal(Localization.Get("VideoInfo.AudioOnly"), Field(panel, "VideoStream"));
        Assert.Equal(Localization.Get("VideoInfo.NotReported"), Field(panel, "AudioTracks"));
        Assert.DoesNotContain(panel.Sections, section => section.Title == Localization.Get("VideoInfo.Picture"));
        panel.Refresh(Snapshot(null) with { FilePath = null });
        Assert.Equal(Localization.Get("VideoInfo.NoMedia"), panel.EmptyMessage);
        Assert.Empty(panel.Sections);
    }

    [Theory]
    [InlineData("arib-std-b67", "HDR (HLG)")]
    [InlineData("bt709", "SDR")]
    [InlineData(null, null)]
    [InlineData("future-transfer", null)]
    public void UsesExplicitTransferAndIdentifiesNominalRate(string? transfer, string? expectedRange)
    {
        var media = VideoPreviewProbe.Read(new()
        {
            Streams = [new()
            {
                Index = 0, CodecType = "video", BitRate = 500000,
                Video = new()
                {
                    FrameRate = new(60, 1), BitsPerRawSample = 10,
                    Color = new() { Transfer = transfer, Primaries = "bt2020" }
                }
            }]
        });
        var panel = new VideoInfoPanelViewModel();
        panel.Refresh(Snapshot(media));
        Assert.Equal(expectedRange ?? Localization.Get("VideoInfo.Unknown"), Field(panel, "DynamicRange"));
        Assert.Equal(Localization.Format("VideoInfo.NominalRate", "60 fps"), Field(panel, "FrameRate"));
        Assert.Equal("500 kb/s", Field(panel, "StreamBitRate"));
        Assert.Equal(Localization.Get("VideoInfo.NotReported"), Field(panel, "ContainerBitRate"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreservesAllAudioTracksAndSeparatesContainerDefaultFromPreviewSelection(bool hasVideo)
    {
        var tracks = new List<MediaStreamInfo>
        {
            new()
            {
                Index = 7, CodecType = "audio", CodecName = "aac", BitRate = 192_000,
                Tags = ImmutableDictionary<string, string>.Empty.Add("TITLE", "Main").Add("LANGUAGE", "jpn"),
                Disposition = ImmutableDictionary<string, int>.Empty.Add("default", 1),
                Audio = new() { SampleRate = 48000, Channels = 6, ChannelLayout = "5.1" }
            },
            new() { Index = 2, CodecType = "audio", CodecName = "flac", Audio = new() { Channels = 2 } }
        };
        if (hasVideo)
        {
            tracks.Add(new() { Index = 3, CodecType = "video", Video = new() { Width = 1280, Height = 720 } });
        }
        var media = VideoPreviewProbe.Read(new() { Streams = [.. tracks], BitRate = 2_000_000 });
        var panel = new VideoInfoPanelViewModel();
        panel.Refresh(Snapshot(media with { AudioStreamIndex = 2 }));
        var firstTitle = Localization.Format("VideoInfo.AudioTrack", 2);
        var secondTitle = Localization.Format("VideoInfo.AudioTrack", 7);
        Assert.Equal(new[] { firstTitle, secondTitle }, panel.Sections.TakeLast(2).Select(section => section.Title));
        var first = panel.Sections[^2];
        var second = panel.Sections[^1];
        Assert.Equal("Main", Field(second, "TrackName"));
        Assert.Equal("jpn", Field(second, "TrackLanguage"));
        Assert.Equal("aac", Field(second, "AudioCodec"));
        Assert.Equal("48000 Hz", Field(second, "SampleRate"));
        Assert.Equal("6", Field(second, "Channels"));
        Assert.Equal("5.1", Field(second, "ChannelLayout"));
        Assert.Equal("192 kb/s", Field(second, "AudioBitRate"));
        Assert.Equal(Localization.Get("Workbench.Yes"), Field(second, "DefaultTrack"));
        Assert.Equal(Localization.Get("Workbench.No"), Field(second, "PreviewSelection"));
        Assert.Equal(Localization.Get("Workbench.Yes"), Field(first, "PreviewSelection"));
        foreach (var key in new[] { "TrackName", "TrackLanguage", "ChannelLayout", "SampleRate", "AudioBitRate", "DefaultTrack" })
        {
            Assert.Equal(Localization.Get("VideoInfo.NotReported"), Field(first, key));
        }
        Assert.Null(panel.EmptyMessage);
        Assert.Equal("2 Mb/s", Field(panel, "ContainerBitRate"));
        if (hasVideo)
        {
            Assert.Equal("1280 × 720", Field(panel, "Dimensions"));
        }
        else
        {
            Assert.Equal(Localization.Get("VideoInfo.AudioOnly"), Field(panel, "VideoStream"));
            Assert.DoesNotContain(panel.Sections, section => section.Title == Localization.Get("VideoInfo.Picture"));
            Assert.DoesNotContain(panel.Sections, section => section.Title == Localization.Get("VideoInfo.Color"));
        }
    }

    private static string Field(VideoInfoSection section, string key) =>
        section.Fields.Single(field => field.Label == Localization.Get("VideoInfo." + key)).Value;

    private static string Field(VideoInfoPanelViewModel panel, string key)
    {
        return panel.Sections.SelectMany(section => section.Fields)
            .Single(field => field.Label == Localization.Get("VideoInfo." + key)).Value;
    }

    private static VideoPreviewSnapshot Snapshot(VideoPreviewMedia? media) =>
        new("source.mkv", VideoPlaybackState.PAUSED, false, default, null, null, null, 1) { MediaInfo = media };
}
