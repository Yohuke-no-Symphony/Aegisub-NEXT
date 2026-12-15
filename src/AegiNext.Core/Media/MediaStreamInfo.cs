using System.Collections.Immutable;

namespace AegiNext.Core.Media;

/// <summary>
/// The source stream index, original type name, and detection facts are retained. Unknown stream types can still exist in the results.
/// </summary>
public sealed record MediaStreamInfo
{
    public required int Index { get; init; }

    public string? CodecType { get; init; }

    public string? CodecName { get; init; }

    public long? BitRate { get; init; }

    public ImmutableDictionary<string, string> Tags { get; init; } = ImmutableDictionary<string, string>.Empty;

    public ImmutableDictionary<string, int> Disposition { get; init; } = ImmutableDictionary<string, int>.Empty;

    public MediaStreamTiming Timing { get; init; } = new();

    public MediaVideoInfo? Video { get; init; }

    public MediaAudioInfo? Audio { get; init; }
}
