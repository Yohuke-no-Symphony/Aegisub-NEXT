using System.Collections.Immutable;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Media;

/// <summary>
/// The information obtained from a single detection includes details about the containers and all media streams involved. This information does not include any decisions regarding which segments should be selected, nor complete verification results for each frame.
/// </summary>
public sealed record MediaAssetInfo
{
    public string? FormatName { get; init; }

    public long? BitRate { get; init; }

    public MediaTime? ReportedStart { get; init; }

    public MediaTime? ReportedDuration { get; init; }

    public ImmutableDictionary<string, string> Tags { get; init; } = ImmutableDictionary<string, string>.Empty;

    public ImmutableArray<MediaStreamInfo> Streams { get; init; } = [];
}
