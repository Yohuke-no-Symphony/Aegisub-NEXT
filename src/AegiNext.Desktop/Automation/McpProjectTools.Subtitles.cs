using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpProjectTools
{
    private const string SUBTITLE_CUE_HELP = "Each cue may specify an existing colorTagId, a unique project colorTagName, " +
        "or colorTagName and colorHex (#RRGGBB) to import or reuse a tag. Returns subtitleIds in input order.";
    private const string SUBTITLE_CUE = $$$"""
        {"type":"object","properties":{"start":{{{TIME}}},"end":{{{TIME}}},"text":{{{TEXT}}},"colorTagId":{{{ID}}},
        "colorTagName":{{{NONEMPTY_TEXT}}},"colorHex":{"type":"string","pattern":"^#[0-9A-Fa-f]{6}$"}},
        "required":["start","end","text"],"additionalProperties":false}
        """;

    private static McpToolResult AddSubtitles(WorkbenchSession session, JsonElement arguments)
    {
        var trackId = GuidArgument(arguments, "trackId");
        var cues = ReadSubtitleCues(ArrayArgument(arguments, "subtitles"), CancellationToken.None);
        ImmutableArray<Guid> subtitleIds = [];
        session.Editor.Apply("Import subtitles", document =>
        {
            var batch = ProjectEditingOperations.PrepareSubtitleBatch(document, trackId, [], cues);
            subtitleIds = batch.SubtitleIds;
            return batch.Document;
        });
        return Result(new { trackId, subtitleIds });
    }

    private static async Task<McpToolResult> ReplaceSubtitlesAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var trackId = GuidArgument(arguments, "trackId");
        var scope = String(arguments, "scope");
        var accepted = Boolean(arguments, "acceptConversionLosses");
        var source = session.DocumentSnapshot;
        McpToolResult? receipt = null;
        await session.ApplyPreparedMcpProjectEditAsync("Tasks.CreateSubtitleClips", "Replace subtitles", token => Task.Run(() =>
        {
            var replaced = ReadReplacedSubtitleIds(source, trackId, scope, arguments);
            var cues = ReadSubtitleCues(ReplacementArray(arguments, "subtitles"), token);
            var batch = ProjectEditingOperations.PrepareSubtitleBatch(source, trackId, replaced, cues, token);
            if (!accepted && !batch.Losses.IsEmpty)
            {
                var details = batch.Losses.Select(loss => $"{loss.SubtitleId}: {string.Join(", ", loss.Fields)}");
                throw new McpOperationException("conversion_confirmation_required",
                    "Replacing these subtitles will discard data. Review before setting acceptConversionLosses.\n" + string.Join("\n", details));
            }

            receipt = Result(new { trackId, replacedCount = replaced.Length, subtitleIds = batch.SubtitleIds });
            return batch.Document;
        }, token), source, cancellationToken);
        return receipt!;
    }

    private static Guid[] ReadReplacedSubtitleIds(ProjectDocument source, Guid trackId, string scope, JsonElement arguments)
    {
        if (scope == "track")
        {
            if (arguments.TryGetProperty("subtitleIds", out _))
            {
                throw Invalid("Omit subtitleIds for track scope.");
            }
            return source.Layers.Where(layer => layer.TrackId == trackId && layer.SubtitleId.HasValue)
                .Select(layer => layer.SubtitleId!.Value).ToArray();
        }
        if (scope != "selection")
        {
            throw Invalid("scope must be track or selection.");
        }
        var ids = ReplacementArray(arguments, "subtitleIds").Select(value => ParseGuid(value, "subtitleIds")).ToArray();
        if (ids.Distinct().Count() != ids.Length)
        {
            throw Invalid("subtitleIds must contain distinct IDs.");
        }
        return ids;
    }

    private static JsonElement.ArrayEnumerator ReplacementArray(JsonElement arguments, string name)
    {
        var items = Require(arguments, name);
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0)
        {
            throw Invalid($"Argument '{name}' must be a nonempty array.");
        }
        return items.EnumerateArray();
    }

    private static SubtitleBatchCue[] ReadSubtitleCues(JsonElement.ArrayEnumerator items, CancellationToken cancellationToken)
    {
        var cues = new List<SubtitleBatchCue>();
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("Each subtitle must be an object containing start, end and text.");
            }
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in item.EnumerateObject())
            {
                if (property.Name is not ("start" or "end" or "text" or "colorTagId" or "colorTagName" or "colorHex") ||
                    !fields.Add(property.Name))
                {
                    throw Invalid($"Unknown or duplicate subtitle field '{property.Name}'.");
                }
            }
            var id = fields.Contains("colorTagId") ? GuidArgument(item, "colorTagId") : (Guid?)null;
            var name = OptionalString(item, "colorTagName");
            var hex = OptionalString(item, "colorHex");
            if (id.HasValue && name is not null || name is null && hex is not null)
            {
                throw Invalid("Supply either colorTagId or colorTagName with optional colorHex.");
            }
            cues.Add(new(Time(item, "start"), Time(item, "end"), String(item, "text", allowEmpty: true), id, name, hex));
        }
        return cues.ToArray();
    }
}
