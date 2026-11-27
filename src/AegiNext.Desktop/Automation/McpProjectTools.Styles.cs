using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpProjectTools
{
    private static McpProjectTool[] StyleTools() =>
    [
        ReadAsync("list_style_presets", "Read personal subtitle styles and the current shared library revision.", ListStylesAsync),
        ReadAsync("list_effect_scripts", "Read built-in and personal effect scripts and the current shared library revision.", ListEffectScriptsAsync,
            Optional("includeSource", FLAG)),
        WriteAsync("save_style_preset", "Add a personal style or update it by presetId. Style patches replace supplied top-level fields. Omit timing to keep it, or set it to null to remove it.", SaveStyleAsync, false,
            Required("expectedLibraryRevision", ID), Optional("presetId", ID), Optional("name", NONEMPTY_TEXT),
            Optional("style", ObjectSchema<SubtitleStyle>()), Optional("timing", ObjectSchema<TimingPostProcessorOptions?>())),
        WriteAsync("delete_style_preset", "Remove one personal style preset. Applied subtitle and track styles retain their settings.", DeleteStyleAsync, true,
            Required("expectedLibraryRevision", ID), Required("presetId", ID)),
        WriteAsync("save_effect_script", "Add a personal version 3 effect script or update a personal preset by UUID. Existing clip instances retain their own source.", SaveEffectScriptAsync, false,
            Required("expectedLibraryRevision", ID), Optional("presetId", ID), Optional("name", NONEMPTY_TEXT), Optional("source", NONEMPTY_TEXT)),
        WriteAsync("delete_effect_script", "Remove a personal effect template by UUID.", DeleteEffectScriptAsync, true,
            Required("expectedLibraryRevision", ID), Required("presetId", ID)),
        Write("edit_subtitle_style", "Patch the base style of one subtitle, preserving existing local overrides. Supplied nested values replace that field.", EditSubtitleStyle, false,
            Required("subtitleId", ID), Required("style", ObjectSchema<SubtitleStyle>())),
        WriteAsync("apply_style_preset", "Apply a personal style to the specified subtitles, resetting their local style overrides as in the workbench.", ApplyStyleAsync, false,
            Required("presetId", ID), Required("subtitleIds", IDS)),
        WriteAsync("set_track_style", "Set a personal default style on a track. Set updateExisting to apply it to all current subtitles on that track.", SetTrackStyleAsync, false,
            Required("presetId", ID), Required("trackId", ID), Optional("updateExisting", FLAG)),
        WriteAsync("apply_timing_post_processor", "Adjust subtitle timings using lead-in, lead-out, adjacency and available video keyframes. Omit subtitleIds to process all subtitles.", ApplyTimingAsync, false,
            Required("options", ObjectSchema<TimingPostProcessorOptions>()), Optional("subtitleIds", IDS))
    ];

    private static async Task<McpToolResult> ListStylesAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var snapshot = await RefreshLibraryAsync(session, cancellationToken);
        return Result(new { libraryRevision = snapshot.Revision, presets = snapshot.Styles.Presets });
    }

    private static async Task<McpToolResult> ListEffectScriptsAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var snapshot = await RefreshLibraryAsync(session, cancellationToken);
        var includeSource = Boolean(arguments, "includeSource");
        return Result(new
        {
            libraryRevision = snapshot.Revision,
            builtIn = BuiltinEffectScripts.Templates.Select(template => new
            {
                presetId = template.Script.Id,
                name = template.Script.Id,
                source = includeSource ? template.Source : null
            }),
            personal = snapshot.Effects.Presets.Select(preset => new
            {
                presetId = preset.Id, preset.Name,
                source = includeSource ? preset.Source : null
            })
        });
    }

    private static async Task<McpToolResult> SaveStyleAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var id = OptionalGuid(arguments, "presetId");
        var newId = id ?? Guid.NewGuid();
        var name = OptionalString(arguments, "name")?.Trim();
        var hasStyle = arguments.TryGetProperty("style", out var style);
        var hasTiming = arguments.TryGetProperty("timing", out var timing);
        if (id is null && name is null)
        {
            throw Invalid("A new style needs a name.");
        }
        var revision = await UpdateLibraryAsync(session, arguments, snapshot =>
        {
            var current = id is null ? null : snapshot.Styles.Presets.FirstOrDefault(preset => preset.Id == id) ??
                throw Missing("Style preset", id.Value);
            var initial = current?.Style ?? new();
            var next = new SubtitleStylePreset(newId, name ?? current!.Name, hasStyle ? PatchStyle(initial, style) : initial,
                hasTiming ? timing.Deserialize<TimingPostProcessorOptions>(ArgumentsJson) : current?.TimingPostProcessor);
            return snapshot with
            {
                Styles = snapshot.Styles with
                {
                    Presets = current is null ? snapshot.Styles.Presets.Add(next) : snapshot.Styles.Presets.Replace(current, next)
                }
            };
        }, cancellationToken);
        return Result(new { presetId = newId, libraryRevision = revision });
    }

    private static async Task<McpToolResult> DeleteStyleAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var id = GuidArgument(arguments, "presetId");
        var revision = await UpdateLibraryAsync(session, arguments, snapshot => snapshot with
        {
            Styles = snapshot.Styles with
            {
                Presets = snapshot.Styles.Presets.Remove(snapshot.Styles.Presets.FirstOrDefault(preset => preset.Id == id) ??
                    throw Missing("Style preset", id))
            }
        }, cancellationToken);
        return Result(new { presetId = id, libraryRevision = revision });
    }

    private static async Task<McpToolResult> SaveEffectScriptAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var id = OptionalGuid(arguments, "presetId");
        var newId = id ?? Guid.NewGuid();
        var name = OptionalString(arguments, "name")?.Trim();
        var source = OptionalString(arguments, "source");
        if (id is null && (name is null || source is null))
        {
            throw Invalid("A new effect needs a name and version 3 source.");
        }
        var revision = await UpdateLibraryAsync(session, arguments, snapshot =>
        {
            var current = id is null ? null : snapshot.Effects.Presets.FirstOrDefault(preset => preset.Id == id) ??
                throw Missing("Effect preset", id.Value);
            var next = new EffectScriptPreset(newId, name ?? current!.Name, source ?? current!.Source);
            return snapshot with
            {
                Effects = snapshot.Effects with
                {
                    Presets = current is null ? snapshot.Effects.Presets.Add(next) : snapshot.Effects.Presets.Replace(current, next)
                }
            };
        }, cancellationToken);
        return Result(new { presetId = newId, libraryRevision = revision });
    }

    private static async Task<McpToolResult> DeleteEffectScriptAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var id = GuidArgument(arguments, "presetId");
        var revision = await UpdateLibraryAsync(session, arguments, snapshot => snapshot with
        {
            Effects = snapshot.Effects with
            {
                Presets = snapshot.Effects.Presets.Remove(snapshot.Effects.Presets.FirstOrDefault(preset => preset.Id == id) ??
                    throw Missing("Effect preset", id))
            }
        }, cancellationToken);
        return Result(new { presetId = id, libraryRevision = revision });
    }

    private static McpToolResult EditSubtitleStyle(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "subtitleId");
        var style = PatchStyle(FindSubtitle(session, id).Style, Require(arguments, "style"));
        session.Editor.Apply("Edit subtitle style", document => ProjectEditingOperations.EditSubtitleStyle(document, id, style));
        return Result(new { subtitleId = id, style });
    }

    private static async Task<McpToolResult> ApplyStyleAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var presetId = GuidArgument(arguments, "presetId");
        var subtitleIds = GuidArray(arguments, "subtitleIds");
        var source = session.DocumentSnapshot;
        var revision = session.TaskInputRevision;
        var library = await RefreshLibraryAsync(session, cancellationToken);
        var preset = library.Styles.Presets.FirstOrDefault(value => value.Id == presetId) ?? throw Missing("Style preset", presetId);
        EnsureProjectInputCurrent(session, source, revision);
        var directory = session.ProjectDirectory;
        await session.ApplyPreparedMcpProjectEditAsync("Tasks.ApplyStylePreset", "Apply subtitle style preset", token =>
            SubtitleStylePresetService.ApplyAsync(preset, source, directory, subtitleIds, token), source, cancellationToken);
        return Result(new { subtitleIds, presetId });
    }

    private static async Task<McpToolResult> SetTrackStyleAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var presetId = GuidArgument(arguments, "presetId");
        var trackId = GuidArgument(arguments, "trackId");
        var updateExisting = Boolean(arguments, "updateExisting");
        var source = session.DocumentSnapshot;
        var revision = session.TaskInputRevision;
        var library = await RefreshLibraryAsync(session, cancellationToken);
        var preset = library.Styles.Presets.FirstOrDefault(value => value.Id == presetId) ?? throw Missing("Style preset", presetId);
        EnsureProjectInputCurrent(session, source, revision);
        cancellationToken.ThrowIfCancellationRequested();
        session.Editor.SetSubtitleTrackStyle(trackId, presetId, preset.Name, preset.Style, updateExisting);
        return Result(new { trackId, presetId, updateExisting });
    }

    private static async Task<McpToolResult> ApplyTimingAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var options = Object<TimingPostProcessorOptions>(arguments, "options");
        options.Validate();
        var source = session.DocumentSnapshot;
        var subtitleIds = arguments.TryGetProperty("subtitleIds", out _) ? GuidArray(arguments, "subtitleIds").ToHashSet() : null;
        if (subtitleIds is not null && source.Subtitles.Count(line => subtitleIds.Contains(line.Id)) != subtitleIds.Count)
        {
            throw new McpOperationException("not_found", "One or more requested subtitles were not found.");
        }
        var count = await session.SubmitMcpProjectTaskAsync(new TimingPostProcessingTask(session, source, session.TaskInputRevision,
            options, new HashSet<string>(StringComparer.Ordinal), subtitleIds, null, automation: true), cancellationToken);
        return Result(new { changedSubtitles = count });
    }

    private static async Task<EffectLibrarySnapshot> RefreshLibraryAsync(WorkbenchSession session, CancellationToken cancellationToken)
    {
        var context = session.ApplicationContext;
        var repository = context.EffectLibrary;
        await context.RunEffectLibraryOperationAsync(() => repository.RefreshAsync(cancellationToken), reportError: false);
        return repository.Snapshot;
    }

    private static async Task<Guid> UpdateLibraryAsync(WorkbenchSession session, JsonElement arguments,
        Func<EffectLibrarySnapshot, EffectLibrarySnapshot> update, CancellationToken cancellationToken)
    {
        var revision = ReadLibraryRevision(arguments);
        var context = session.ApplicationContext;
        var repository = context.EffectLibrary;
        try
        {
            await context.RunEffectLibraryOperationAsync(() => repository.UpdateAsync(revision, update, cancellationToken: cancellationToken),
                reportError: false);
        }
        catch (InvalidOperationException) when (repository.Snapshot.Revision != revision)
        {
            throw LibraryChanged();
        }
        return repository.Snapshot.Revision;
    }

    private static Guid ReadLibraryRevision(JsonElement arguments)
    {
        var value = Require(arguments, "expectedLibraryRevision");
        return value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var revision)
            ? revision : throw Invalid("expectedLibraryRevision must be the library revision UUID.");
    }

    private static McpOperationException LibraryChanged() =>
        new("library_changed", "The shared library changed. Read its current revision and retry.");

    private static SubtitleStyle PatchStyle(SubtitleStyle original, JsonElement patch)
    {
        if (patch.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("style must be an object of subtitle style fields.");
        }
        var json = JsonSerializer.SerializeToNode(original, ArgumentsJson)!.AsObject();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in patch.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                throw Invalid($"Duplicate style field '{property.Name}'.");
            }
            json[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        }
        return json.Deserialize<SubtitleStyle>(ArgumentsJson)!;
    }

    private static void EnsureProjectInputCurrent(WorkbenchSession session, ProjectDocument source, long revision)
    {
        session.EnsureMcpProjectEditAllowed();
        if (!session.IsMcpProjectInputCurrent(source, revision))
        {
            throw new McpOperationException("project_changed", "The project changed. Read current project data and retry.");
        }
    }
}
