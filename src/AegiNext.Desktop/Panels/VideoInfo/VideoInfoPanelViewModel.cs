using AegiNext.Core.Media;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Panels.VideoInfo;

internal sealed class VideoInfoPanelViewModel : ObservableObject
{
    private VideoPreviewMedia? source;
    private string? sourcePath;
    private string? language;
    private string? emptyKey;
    private string? emptyMessage;
    private IReadOnlyList<VideoInfoSection> sections = [];

    private IReadOnlyList<VideoInfoMetadataNode> metadata = [];

    public IReadOnlyList<VideoInfoMetadataNode> Metadata
    {
        get => metadata;
        private set => SetProperty(ref metadata, value);
    }

    public IReadOnlyList<VideoInfoSection> Sections
    {
        get => sections;
        private set => SetProperty(ref sections, value);
    }

    public string? EmptyMessage
    {
        get => emptyMessage;
        private set => SetProperty(ref emptyMessage, value);
    }

    internal void Refresh(VideoPreviewSnapshot snapshot)
    {
        var media = snapshot.MediaInfo;
        var key = media switch
        {
            _ when snapshot.IsOpening => "Opening",
            _ when snapshot.FilePath is null => "NoMedia",
            null when snapshot.Error is not null => "Unavailable",
            null => "NoMedia",
            _ => null
        };
        var currentLanguage = Localization.CurrentLanguageID;
        if (ReferenceEquals(source, media) && sourcePath == snapshot.FilePath && emptyKey == key && language == currentLanguage)
        {
            return;
        }

        source = media;
        sourcePath = snapshot.FilePath;
        emptyKey = key;
        language = currentLanguage;
        EmptyMessage = key is null ? null : Text(key);
        Sections = key is null && media is not null ? CreateSections(snapshot.FilePath!, media) : [];
        Metadata = key is null && media?.SourceMetadata is { } raw ? VideoInfoMetadataNode.CreateRoots(raw) : [];
    }

    private static IReadOnlyList<VideoInfoSection> CreateSections(string path, VideoPreviewMedia media)
    {
        var asset = media.SourceAsset;
        var stream = asset?.Streams.FirstOrDefault(candidate => candidate.Index == media.VideoStreamIndex);
        var video = stream?.Video;
        var duration = asset?.ReportedDuration ?? media.Duration;
        List<VideoInfoField> file =
        [
            Field("FileName", Path.GetFileName(path)),
            Field("Container", asset?.FormatName),
            Field("Duration", duration.HasValue ? TimelineTimeText.Format(duration.Value) : null)
        ];
        List<VideoInfoSection> sections = [new(Text("File"), file)];
        if (media.IsAudioOnly)
        {
            file.Add(Field("VideoStream", Text("AudioOnly")));
            file.Add(Field("ContainerBitRate", FormatBitRate(asset?.BitRate)));
        }
        else
        {
            file.Add(Field("StreamIndex", media.VideoStreamIndex?.ToString()));
            file.Add(Field("Codec", stream?.CodecName));
            var width = video?.Width ?? media.VideoWidth;
            var height = video?.Height ?? media.VideoHeight;
            sections.Add(new(Text("Picture"), [
                Field("Dimensions", width.HasValue && height.HasValue ? $"{width} × {height}" : null),
                Field("FrameRate", FormatFrameRate(video, media.FrameRate)),
                Field("PixelFormat", video?.PixelFormat),
                Field("BitDepth", video?.BitsPerRawSample?.ToString())
            ]));
            sections.Add(new(Text("BitRate"), [
                Field("StreamBitRate", FormatBitRate(stream?.BitRate)),
                Field("ContainerBitRate", FormatBitRate(asset?.BitRate))
            ]));
            sections.Add(new(Text("Color"), ColorFields(video)));
        }

        var audioStreams = asset?.Streams.Where(candidate => candidate.CodecType == "audio").OrderBy(candidate => candidate.Index).ToArray();
        if (audioStreams is not { Length: > 0 })
        {
            file.Add(Field("AudioTracks", audioStreams is null ? null : Text("NoAudioTracks")));
        }
        else
        {
            foreach (var audio in audioStreams)
            {
                sections.Add(AudioSection(audio, media.AudioStreamIndex));
            }
        }
        return sections;
    }

    private static VideoInfoSection AudioSection(MediaStreamInfo stream, int? selectedIndex)
    {
        var audio = stream.Audio;
        var defaultTrack = stream.Disposition.TryGetValue("default", out var flag) ? YesNo(flag == 1) : null;
        return new(Localization.Format("VideoInfo.AudioTrack", stream.Index), [
            Field("TrackName", ReadTag(stream, "title")),
            Field("TrackLanguage", ReadTag(stream, "language")),
            Field("AudioCodec", stream.CodecName),
            Field("SampleRate", audio?.SampleRate is { } rate ? $"{rate} Hz" : null),
            Field("Channels", audio?.Channels?.ToString()),
            Field("ChannelLayout", audio?.ChannelLayout),
            Field("AudioBitRate", FormatBitRate(stream.BitRate)),
            Field("DefaultTrack", defaultTrack),
            Field("PreviewSelection", YesNo(stream.Index == selectedIndex))
        ]);
    }

    private static string? ReadTag(MediaStreamInfo stream, string name)
    {
        var text = stream.Tags.FirstOrDefault(pair => pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string YesNo(bool value) => Localization.Get(value ? "Workbench.Yes" : "Workbench.No");

    private static List<VideoInfoField> ColorFields(MediaVideoInfo? video)
    {
        var color = video?.Color;
        List<VideoInfoField> fields =
        [
            Field("DynamicRange", color switch
            {
                { IsPq: true } => "HDR (PQ)",
                { IsHlg: true } => "HDR (HLG)",
                { Transfer: "bt709" or "gamma22" or "gamma28" or "smpte170m" or "smpte240m"
                    or "iec61966-2-1" or "bt2020-10" or "bt2020-12" or "bt470m" or "bt470bg" } => "SDR",
                _ => Text("Unknown")
            }),
            Field("Transfer", color?.Transfer),
            Field("Primaries", color?.Primaries),
            Field("Matrix", color?.Matrix),
            Field("Range", color?.Range)
        ];
        if (video is null)
        {
            return fields;
        }

        foreach (var display in video.MasteringDisplays)
        {
            AddLuminance(fields, "MinLuminance", display.MinLuminance);
            AddLuminance(fields, "MaxLuminance", display.MaxLuminance);
        }
        foreach (var light in video.ContentLightLevels)
        {
            if (light.MaxContentLightLevel is { } peak)
            {
                fields.Add(new("MaxCLL", $"{peak} cd/m²"));
            }
            if (light.MaxFrameAverageLightLevel is { } average)
            {
                fields.Add(new("MaxFALL", $"{average} cd/m²"));
            }
        }
        return fields;
    }

    private static void AddLuminance(List<VideoInfoField> fields, string key, MediaRatio? ratio)
    {
        if (ratio is not null)
        {
            fields.Add(Field(key, $"{(decimal)ratio.Numerator / ratio.Denominator:0.########} cd/m²"));
        }
    }

    private static string? FormatFrameRate(MediaVideoInfo? video, MediaRatio? fallback)
    {
        var rate = video?.AverageFrameRate ?? video?.FrameRate ?? fallback;
        if (rate is null)
        {
            return null;
        }
        var value = rate.Denominator == 1
            ? $"{rate.Numerator} fps"
            : $"{(decimal)rate.Numerator / rate.Denominator:0.###} fps ({rate.Numerator}/{rate.Denominator})";
        return video is { AverageFrameRate: null, FrameRate: not null }
            ? Localization.Format("VideoInfo.NominalRate", value)
            : value;
    }

    private static string? FormatBitRate(long? bitsPerSecond) => bitsPerSecond switch
    {
        >= 1_000_000 => $"{bitsPerSecond.Value / 1_000_000m:0.###} Mb/s",
        > 0 => $"{bitsPerSecond.Value / 1000m:0.###} kb/s",
        _ => null
    };

    private static VideoInfoField Field(string key, string? value) => new(Text(key), value ?? Text("NotReported"));
    private static string Text(string key) => Localization.Get("VideoInfo." + key);
}
