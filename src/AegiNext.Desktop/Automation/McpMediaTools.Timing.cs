using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Koumori;
using AegiNext.Desktop.Workspace;
using AegiNext.Koumori;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    private static async Task<McpToolResult> RunTimingAnalysisAsync(WorkbenchSession session, CancellationToken cancellationToken)
    {
        session.EnsureMcpProjectEditAllowed();
        if (!session.CanAnalyzeKoumori)
        {
            throw new McpOperationException("timing_analysis_unavailable", "Enable Koumori and open media with a usable audio stream.");
        }

        await session.AnalyzeKoumoriAsync(cancellationToken, progress: null, commitDrafts: false);
        var preview = session.GetMcpTimingResult();
        return McpToolResult.From(new
        {
            preview.ResultId,
            preview.Result.ModelId,
            Executions = preview.Result.Executions.Select(item => new
            {
                item.Stage, Backend = item.Backend.ToString(), item.Provider, item.Verified
            }).ToArray(),
            DurationUs = ToMicroseconds(preview.Duration),
            SegmentCount = preview.Result.Segments.Count,
            BoundaryCount = preview.Result.Boundaries.Count
        });
    }

    private static McpToolResult GetTimingResult(WorkbenchSession session, JsonElement arguments)
    {
        var requested = arguments.TryGetProperty("resultId", out var resultId) ? ReadId(resultId, "resultId") : (Guid?)null;
        var preview = session.GetMcpTimingResult(requested);
        var kind = ReadString(arguments, "kind", "segments");
        var offset = ReadInt(arguments, "offset", 0, 0, int.MaxValue);
        var limit = ReadInt(arguments, "limit", 100, 1, 500);
        var count = kind switch
        {
            "segments" => preview.Result.Segments.Count,
            "boundaries" => preview.Result.Boundaries.Count,
            _ => throw InvalidArguments("kind must be segments or boundaries.")
        };

        if (offset > count)
        {
            throw InvalidArguments("offset exceeds the result count.");
        }

        var end = offset + Math.Min(limit, count - offset);
        object items = kind == "segments"
            ? preview.Result.Segments.Skip(offset).Take(end - offset).Select((value, index) => new
            {
                Index = offset + index,
                StartTimeUs = ToMicroseconds(value.StartTime),
                EndTimeUs = ToMicroseconds(value.EndTime),
                value.StartSample,
                value.EndSample,
                value.Score,
                value.Slot,
                value.Lane
            }).ToArray()
            : preview.Result.Boundaries.Skip(offset).Take(end - offset).Select((value, index) => new
            {
                Index = offset + index,
                TimeUs = ToMicroseconds(value.Time),
                value.Sample,
                Kind = value.Kind == KoumoriBoundaryKind.Start ? "start" : "end",
                value.Score,
                value.Slot
            }).ToArray();

        return McpToolResult.From(new
        {
            preview.ResultId,
            preview.Result.ModelId,
            Executions = preview.Result.Executions.Select(item => new
            {
                item.Stage, Backend = item.Backend.ToString(), item.Provider, item.Verified
            }).ToArray(),
            DurationUs = ToMicroseconds(preview.Duration),
            SampleRate = KoumoriAnalyzer.SAMPLE_RATE,
            RangeStartSample = preview.Result.Range.StartSample,
            RangeEndSample = preview.Result.Range.EndSample,
            Kind = kind,
            Offset = offset,
            Total = count,
            NextOffset = end < count ? (int?)end : null,
            Items = items
        });
    }

    private static McpToolResult ApplyTimingResult(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        session.EnsureMcpProjectEditAllowed();
        if (!arguments.TryGetProperty("resultId", out var value))
        {
            throw InvalidArguments("resultId is required.");
        }

        var preview = session.GetMcpTimingResult(ReadId(value, "resultId"));
        if (!session.IsKoumoriPreviewCurrent(preview))
        {
            throw new McpOperationException("timing_result_stale", "The project changed after timing analysis. Run analysis again before applying it.");
        }

        var intervals = ReadTimingIntervals(arguments, preview);
        if (intervals.Count == 0)
        {
            throw new McpOperationException("timing_result_empty", "The result has no intervals to apply.");
        }

        var previousTracks = session.DocumentSnapshot.Tracks.Select(track => track.Id).ToHashSet();
        cancellationToken.ThrowIfCancellationRequested();
        var count = session.ApplyKoumoriPreview(preview, intervals);
        return McpToolResult.From(new
        {
            preview.ResultId,
            AppliedCount = count,
            TrackIds = session.DocumentSnapshot.Tracks.Where(track => !previousTracks.Contains(track.Id)).Select(track => track.Id).ToArray()
        });
    }

    private static List<MediaTimeRange> ReadTimingIntervals(JsonElement arguments, KoumoriPreview preview)
    {
        var hasIndexes = arguments.TryGetProperty("segmentIndexes", out var indexes);
        if (arguments.TryGetProperty("intervals", out var intervals))
        {
            if (hasIndexes || intervals.ValueKind != JsonValueKind.Array || intervals.GetArrayLength() == 0)
            {
                throw InvalidArguments("Supply adjusted intervals or segmentIndexes.");
            }

            return intervals.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Object
                ? ReadExplicitRange(value, preview.Duration) : throw InvalidArguments("Each interval must be an object.")).ToList();
        }

        var segments = preview.Result.Segments;
        var selected = hasIndexes ? ReadSegmentIndexes(indexes, segments.Count).Select(index => segments[index]) : segments;
        var ranges = new List<MediaTimeRange>();
        foreach (var segment in selected)
        {
            var start = segment.StartTime < MediaTime.Zero ? MediaTime.Zero : segment.StartTime;
            var end = segment.EndTime > preview.Duration ? preview.Duration : segment.EndTime;
            if (start < end)
            {
                ranges.Add(new(start, end));
            }
        }

        return ranges;
    }

    private static List<int> ReadSegmentIndexes(JsonElement indexes, int segmentCount)
    {
        if (indexes.ValueKind != JsonValueKind.Array || indexes.GetArrayLength() == 0)
        {
            throw InvalidArguments("segmentIndexes must be a nonempty array.");
        }

        var selected = new List<int>();
        var unique = new HashSet<int>();
        foreach (var value in indexes.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var index) || index < 0 ||
                index >= segmentCount || !unique.Add(index))
            {
                throw InvalidArguments("segmentIndexes must contain unique indexes in the result range.");
            }

            selected.Add(index);
        }

        return selected;
    }
}
