using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Automation;

internal sealed record McpKaraokeGroup(Guid SegmentId, string Text, int Utf16Start, int Utf16Length,
    long StartTimeUs, long EndTimeUs, string HighlightKind, bool Enabled)
{
    internal static IEnumerable<McpKaraokeGroup>? Read(SubtitleLine line, ProjectLayer layer)
    {
        if (line.Karaoke.IsEmpty && line.InactiveKaraoke.IsEmpty)
        {
            return null;
        }

        var origin = line.Start - layer.AnimationOffset;
        var active = line.Karaoke.Select(segment => Project(segment, true));
        if (line.InactiveKaraoke.IsEmpty)
        {
            return active;
        }
        var inactive = line.InactiveKaraoke.Select(segment => Project(segment, false));
        return line.Karaoke.IsEmpty ? inactive : active.Concat(inactive).OrderBy(group => group.Utf16Start);

        McpKaraokeGroup Project(KaraokeSegment segment, bool enabled) =>
            new(segment.Id, line.Text.Substring(segment.Utf16Start, segment.Utf16Length), segment.Utf16Start, segment.Utf16Length,
                McpProjectTimeConverter.ToMicroseconds(origin + segment.Start), McpProjectTimeConverter.ToMicroseconds(origin + segment.End),
                segment.HighlightKind.ToString().ToLowerInvariant(), enabled);
    }
}
