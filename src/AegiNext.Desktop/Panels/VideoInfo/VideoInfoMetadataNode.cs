using System.Text.Json;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Panels.VideoInfo;

internal sealed class VideoInfoMetadataNode(string label, JsonElement element)
{
    private IReadOnlyList<VideoInfoMetadataNode>? children;

    public string Label { get; } = label;

    public string? Value => element.ValueKind switch
    {
        JsonValueKind.Object or JsonValueKind.Array => null,
        JsonValueKind.String => element.GetString(),
        _ => element.GetRawText()
    };

    public IReadOnlyList<VideoInfoMetadataNode> Children => children ??= element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject()
            .Select(property => new VideoInfoMetadataNode(property.Name, property.Value)).ToArray(),
        JsonValueKind.Array => element.EnumerateArray()
            .Select((item, index) => new VideoInfoMetadataNode(GetArrayLabel(item, index), item)).ToArray(),
        _ => []
    };

    internal static IReadOnlyList<VideoInfoMetadataNode> CreateRoots(JsonElement? metadata)
    {
        if (metadata is not { ValueKind: JsonValueKind.Object } report)
        {
            return [];
        }

        return report.EnumerateObject().Select(property =>
        {
            var label = property.Name switch
            {
                "format" => Localization.Get("VideoInfo.Container"),
                "streams" => Localization.Get("VideoInfo.Streams"),
                "chapters" => Localization.Get("VideoInfo.Chapters"),
                "programs" => Localization.Get("VideoInfo.Programs"),
                "stream_groups" => Localization.Get("VideoInfo.StreamGroups"),
                _ => property.Name
            };
            return new VideoInfoMetadataNode(label, property.Value);
        }).ToArray();
    }

    private static string GetArrayLabel(JsonElement item, int index)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            if (item.TryGetProperty("codec_type", out var type))
            {
                var streamIndex = item.TryGetProperty("index", out var number) ? number.ToString() : index.ToString();
                return item.TryGetProperty("codec_name", out var codec)
                    ? $"#{streamIndex} · {type} · {codec}"
                    : $"#{streamIndex} · {type}";
            }
            if (item.TryGetProperty("side_data_type", out var sideData))
            {
                return sideData.ToString();
            }
            if (item.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object &&
                tags.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
            {
                return $"[{index}] {title.GetString()}";
            }
        }
        return $"[{index}]";
    }
}
