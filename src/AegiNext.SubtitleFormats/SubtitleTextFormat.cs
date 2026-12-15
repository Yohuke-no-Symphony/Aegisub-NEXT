using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.SubtitleFormats;

/// <summary>Strict, culture-neutral plain text and SRT exchange; rich text tags are not implicitly interpreted.</summary>
public static partial class SubtitleTextFormat
{
    /// <summary>Parsing SRT, retaining multiple lines of content; invalid entries will be completely rejected, and no attempt will be made to bypass them.</summary>
    public static ImmutableArray<SubtitleLine> ParseSrt(string text, SubtitleStyle? style = null)
    {
        CheckText(text);
        var lines = Normalize(text).TrimStart('\uFEFF').Split('\n');
        var result = ImmutableArray.CreateBuilder<SubtitleLine>();
        var index = 0;
        while (index < lines.Length)
        {
            if (string.IsNullOrWhiteSpace(lines[index]))
            {
                index++;
                continue;
            }

            if (!int.TryParse(lines[index++], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0 || index >= lines.Length)
            {
                throw new InvalidDataException($"SRT line {index} is missing a positive integer sequence number.");
            }

            var match = TimestampLine().Match(lines[index++]);
            if (!match.Success)
            {
                throw new InvalidDataException($"SRT line {index} has an invalid time format.");
            }

            var start = ParseTime(match.Groups[1].Value);
            var end = ParseTime(match.Groups[2].Value);
            if (start >= end)
            {
                throw new InvalidDataException("SRT end times must be later than start times.");
            }

            var content = new List<string>();
            while (index < lines.Length && !string.IsNullOrWhiteSpace(lines[index]))
            {
                content.Add(lines[index++]);
            }

            if (content.Count == 0 || result.Count >= 100000)
            {
                throw new InvalidDataException("SRT entries are empty or exceed the count limit.");
            }

            result.Add(new() { Start = start, End = end, Text = string.Join('\n', content), Style = style ?? new() });
        }

        return result.ToImmutable();
    }

    /// <summary>Output SRT. Quantize down to milliseconds at the beginning and up to milliseconds at the end. Keep the positive durations and explicitly reject negative times.</summary>
    public static string WriteSrt(IEnumerable<SubtitleLine> lines, MediaTime timeOffset = default)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = new StringBuilder();
        var index = 0;
        foreach (var line in lines.OrderBy(line => line.Start))
        {
            CheckText(line.Text);
            if (string.IsNullOrWhiteSpace(line.Text))
            {
                continue;
            }
            var start = line.Start + timeOffset;
            var end = line.End + timeOffset;
            if (start < MediaTime.Zero)
            {
                throw new InvalidDataException($"SRT subtitle {line.Id} has a negative external start time of {start}. Adjust the interval or playback origin; it will not be clipped automatically.");
            }
            if (start >= end || string.IsNullOrWhiteSpace(line.Text) ||
                Normalize(line.Text).Split('\n').Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidDataException("SRT does not support negative times, blank text lines, or invalid intervals.");
            }

            result.AppendLine((++index).ToString(CultureInfo.InvariantCulture));
            result.Append(FormatTime(start, MediaTimeRounding.FLOOR)).Append(" --> ")
                .AppendLine(FormatTime(end, MediaTimeRounding.CEILING));
            result.AppendLine(Normalize(line.Text)).AppendLine();
            if (index > 100000)
            {
                throw new InvalidDataException("Subtitle exchange content exceeds the size limit.");
            }
        }

        return result.ToString();
    }

    /// <summary>A subtitle is generated for each non-empty text line; the duration and starting point must be specified explicitly or use the default value of two seconds/zero.</summary>
    public static ImmutableArray<SubtitleLine> ImportText(string text, MediaTime? lineDuration = null,
        MediaTime? start = null, SubtitleStyle? style = null)
    {
        CheckText(text);
        var duration = lineDuration ?? new MediaTime(2);
        if (duration <= MediaTime.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lineDuration));
        }

        var position = start ?? MediaTime.Zero;
        var result = ImmutableArray.CreateBuilder<SubtitleLine>();
        foreach (var content in Normalize(text).TrimStart('\uFEFF').Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            if (result.Count >= 100000)
            {
                throw new InvalidDataException("The text line count exceeds the limit.");
            }

            result.Add(new() { Start = position, End = position + duration, Text = content, Style = style ?? new() });
            position += duration;
        }

        return result.ToImmutable();
    }

    /// <summary>Outputs subtitle text only. Timing and styling are outside the TXT format.</summary>
    public static string WriteText(IEnumerable<SubtitleLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = string.Join('\n', lines.Select(line => Normalize(line.Text)));
        CheckText(result);
        return result;
    }

    private static MediaTime ParseTime(string value)
    {
        var parts = value.Split(':', ',');
        var hours = long.Parse(parts[0], CultureInfo.InvariantCulture);
        var minutes = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var seconds = int.Parse(parts[2], CultureInfo.InvariantCulture);
        var milliseconds = int.Parse(parts[3], CultureInfo.InvariantCulture);
        return new(checked(((hours * 60 + minutes) * 60 + seconds) * 1000 + milliseconds), 1000);
    }

    private static string FormatTime(MediaTime time, MediaTimeRounding rounding)
    {
        var milliseconds = time.ToTimestamp(new(1, 1000), rounding).Value;
        return string.Create(CultureInfo.InvariantCulture,
            $"{milliseconds / 3600000:00}:{milliseconds / 60000 % 60:00}:{milliseconds / 1000 % 60:00},{milliseconds % 1000:000}");
    }

    private static string Normalize(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    private static void CheckText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Contains('\0'))
        {
            throw new InvalidDataException("Subtitle exchange content contains null characters.");
        }

        ProjectValidator.ValidateText(text);
    }

    [GeneratedRegex(@"^([0-9]{2,9}:[0-5][0-9]:[0-5][0-9],[0-9]{3})\s+-->\s+([0-9]{2,9}:[0-5][0-9]:[0-5][0-9],[0-9]{3})$", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampLine();
}
