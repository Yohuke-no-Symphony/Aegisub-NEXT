using System.Collections.Immutable;
using System.Text.Json.Serialization;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Projects;

/// <summary>Subtitle lines with stable identifiers and precise half-open time intervals; the karaoke time corresponds to the content origin of the subtitle layer.</summary>
public sealed record SubtitleLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public MediaTime Start { get; init; }
    public MediaTime End { get; init; } = new(2);
    public string Text { get; init; } = string.Empty;
    public string StyleName { get; init; } = "Default";
    public Guid? StylePresetId { get; init; }
    public Guid? ColorTagId { get; init; }
    public Guid? SpeakerId { get; init; }
    public SubtitleStyle Style { get; init; } = new();
    public ImmutableArray<SubtitleInlineSpan> InlineSpans { get; init; } = [];
    public ImmutableArray<SubtitleAnimationRange> AnimationRanges { get; init; } = [];
    public ImmutableArray<SubtitleKaraokeStyleSpan> KaraokeStyleSpans { get; init; } = [];
    public ImmutableArray<KaraokeSegment> Karaoke { get; init; } = [];
    public ImmutableArray<KaraokeSegment> InactiveKaraoke { get; init; } = [];
    public KaraokeHighlightStyle? KaraokeStyle { get; init; }

    [JsonIgnore]
    public SubtitleContentKind ContentKind => !Karaoke.IsDefaultOrEmpty ? SubtitleContentKind.KARAOKE :
        !InlineSpans.IsDefaultOrEmpty && InlineSpans.Any(span => span.Style.HasOverrides)
            ? SubtitleContentKind.RICH_TEXT : SubtitleContentKind.PLAIN;
}
