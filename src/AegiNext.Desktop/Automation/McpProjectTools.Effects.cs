using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpProjectTools
{
    private const string PARAMETER_LITERALS = """
        {"type":"object","description":"Map from parameter names to AegiNext effect script literals. Text values include their DSL quotes.","additionalProperties":{"type":"string"}}
        """;
    private const string ANIMATION_VALUE = """
        {"oneOf":[{"type":"number"},{"type":"object","properties":{"x":{"type":"number"},"y":{"type":"number"},"z":{"type":"number"}},"required":["x","y"],"additionalProperties":false},{"type":"object","properties":{"red":{"type":"number"},"green":{"type":"number"},"blue":{"type":"number"},"alpha":{"type":"number"}},"required":["red","green","blue","alpha"],"additionalProperties":false}]}
        """;

    private static McpProjectTool[] EffectTools() =>
    [
        Read("list_effects", "Read the effects attached to one clip in effect stack order.", ListEffects, Required("clipId", ID)),
        ReadAsync("validate_effect_script", "Parse and bind a version 3 AegiNext script. With clipIds, also compile the script against those project clips.", ValidateEffectAsync,
            Required("source", NONEMPTY_TEXT), Optional("clipIds", IDS), Optional("parameters", PARAMETER_LITERALS),
            Optional("target", ObjectSchema<AnimationTrackTarget>())),
        WriteAsync("add_effect", "Attach an independent effect script instance to the specified clips. Supply exactly one declared presetId or version 3 source.", AddEffectAsync, false,
            Required("clipIds", IDS), Optional("presetId", NONEMPTY_TEXT), Optional("source", NONEMPTY_TEXT),
            Optional("name", NONEMPTY_TEXT), Optional("parameters", PARAMETER_LITERALS),
            Optional("target", ObjectSchema<AnimationTrackTarget>())),
        WriteAsync("update_effect", "Edit the name, parameter values, content-clock interval, enabled state or zero-based instance order in one edit.", UpdateEffectAsync, false,
            Required("clipId", ID), Required("effectId", ID), Optional("name", NONEMPTY_TEXT), Optional("parameters", PARAMETER_LITERALS),
            Optional("start", TIME), Optional("end", TIME), Optional("enabled", FLAG), Optional("index", INDEX)),
        Write("delete_effect", "Remove one effect instance from its clip.", DeleteEffect, true,
            Required("clipId", ID), Required("effectId", ID)),
        Write("move_effect_row", "Move an effect instance or native animation row within the mixed stack. Omit before to move to the end.", MoveEffectRow, false,
            Required("clipId", ID), Required("row", ObjectSchema<TimelineEffectRowIdentity>()),
            Optional("before", ObjectSchema<TimelineEffectRowIdentity>())),
        Write("set_keyframe", "Create or replace a native keyframe at an exact clip-content time. value accepts a scalar, vector or linear RGBA.", SetKeyframe, false,
            Required("clipId", ID), Required("target", ObjectSchema<AnimationTrackTarget>()), Required("time", TIME),
            Required("value", ANIMATION_VALUE), Optional("interpolation", ObjectSchema<KeyframeInterpolation>()), Optional("exponent", NUMBER)),
        Write("delete_keyframe", "Remove one native keyframe at the specified content time.", DeleteKeyframe, true,
            Required("clipId", ID), Required("target", ObjectSchema<AnimationTrackTarget>()), Required("time", TIME)),
        Write("clear_animation", "Clear native animation rows for the given clips. Supply target to clear a single complete property target.", ClearAnimation, true,
            Required("clipIds", IDS), Optional("target", ObjectSchema<AnimationTrackTarget>())),
        Write("set_animation_transform", "Add or update a transform operation on an ordered animation track. Supply operationId to update. A new track requires initialValue.", SetAnimationTransform, false,
            Required("clipId", ID), Required("target", ObjectSchema<AnimationTrackTarget>()), Optional("operationId", ID),
            Required("start", TIME), Required("end", TIME), Required("value", ANIMATION_VALUE), Optional("acceleration", NUMBER),
            Optional("index", INDEX), Optional("initialValue", ANIMATION_VALUE)),
        Write("delete_animation_transform", "Remove one ordered transform operation.", DeleteAnimationTransform, true,
            Required("clipId", ID), Required("target", ObjectSchema<AnimationTrackTarget>()), Required("operationId", ID))
    ];

    private static McpToolResult ListEffects(WorkbenchSession session, JsonElement arguments)
    {
        var clip = FindClip(session, GuidArgument(arguments, "clipId"));
        return Result(new { clipId = clip.Id, effects = clip.Effects.Select(EffectSummary), rows = clip.EffectRowOrder });
    }

    private static async Task<McpToolResult> ValidateEffectAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var source = String(arguments, "source");
        var parameters = ReadEffectParameters(arguments);
        var target = arguments.TryGetProperty("target", out _) ? Object<AnimationTrackTarget>(arguments, "target") : (AnimationTrackTarget?)null;
        var targets = arguments.TryGetProperty("clipIds", out _) ? GuidArray(arguments, "clipIds") : [];
        if (target.HasValue && targets.Length == 0)
        {
            throw Invalid("A target requires clipIds to validate against.");
        }
        var document = session.DocumentSnapshot;
        return await Task.Run(() =>
        {
            var script = EffectScriptParser.Parse(source);
            var bound = EffectScriptParameterBinder.Bind(script, parameters);
            if (targets.Length > 0)
            {
                _ = ProjectEditingOperations.AddEffectInstances(document, targets, script.Id, source, bound, target, cancellationToken);
            }
            return Result(new
            {
                script.Id, script.ShortClipPolicy, validatedClipIds = targets,
                parameters = script.Parameters.Select(parameter => new
                {
                    parameter.Name, parameter.Label, parameter.Kind, defaultValue = parameter.DefaultValue.ToSource(),
                    value = bound[parameter.Name].ToSource(), options = parameter.Options.Select(Choice),
                    suggestions = parameter.Suggestions.Select(Choice)
                })
            });
        }, cancellationToken);
    }

    private static async Task<McpToolResult> AddEffectAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var clipIds = GuidArray(arguments, "clipIds");
        var source = OptionalString(arguments, "source");
        var presetId = OptionalString(arguments, "presetId");
        if ((source is null) == (presetId is null))
        {
            throw Invalid("Supply either source or presetId.");
        }
        var name = OptionalString(arguments, "name");
        var before = session.DocumentSnapshot;
        if (presetId is not null)
        {
            if (Guid.TryParse(presetId, out _))
            {
                var revision = session.TaskInputRevision;
                _ = await RefreshLibraryAsync(session, cancellationToken);
                EnsureProjectInputCurrent(session, before, revision);
            }
            var (presetSource, presetName) = ResolveEffectPreset(session, presetId);
            source = presetSource;
            name ??= presetName;
        }
        var parameters = ReadEffectParameters(arguments);
        var target = arguments.TryGetProperty("target", out _) ? Object<AnimationTrackTarget>(arguments, "target") : (AnimationTrackTarget?)null;
        var scriptSource = source!;
        var added = await session.ApplyPreparedMcpProjectEditAsync("Tasks.ApplyEffectScript", "Add effect instances", token =>
            Task.Run(() => ProjectEditingOperations.AddEffectInstances(before, clipIds,
                name ?? EffectScriptParser.Parse(scriptSource).Id, scriptSource, parameters, target, token), token),
            before, cancellationToken);
        var previousIds = before.Layers.Where(layer => clipIds.Contains(layer.Id)).SelectMany(layer => layer.Effects)
            .Select(effect => effect.Id).ToHashSet();
        return Result(new
        {
            effects = added.Layers.Where(layer => clipIds.Contains(layer.Id)).SelectMany(layer => layer.Effects
                .Where(effect => !previousIds.Contains(effect.Id)).Select(effect => new { clipId = layer.Id, effectId = effect.Id }))
        });
    }

    private static async Task<McpToolResult> UpdateEffectAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var effectId = GuidArgument(arguments, "effectId");
        var name = OptionalString(arguments, "name");
        var parameters = ReadEffectParameters(arguments);
        var start = arguments.TryGetProperty("start", out _) ? Time(arguments, "start") : (AegiNext.Core.Timing.MediaTime?)null;
        var end = arguments.TryGetProperty("end", out _) ? Time(arguments, "end") : (AegiNext.Core.Timing.MediaTime?)null;
        var enabled = arguments.TryGetProperty("enabled", out _) ? Boolean(arguments, "enabled") : (bool?)null;
        var index = arguments.TryGetProperty("index", out _) ? Integer(arguments, "index") : (int?)null;
        if (name is null && parameters is null && start is null && end is null && enabled is null && index is null)
        {
            throw Invalid("Supply at least one effect field to update.");
        }

        var source = session.DocumentSnapshot;
        var updated = await session.ApplyPreparedMcpProjectEditAsync("Tasks.ApplyEffectScript", "Update effect instance", token =>
            Task.Run(() =>
            {
                var document = ProjectEditingOperations.UpdateEffectInstances(source, [new(clipId, effectId)], effect =>
                    effect with
                    {
                        Name = name ?? effect.Name,
                        Start = start ?? effect.Start,
                        End = end ?? effect.End,
                        IsEnabled = enabled ?? effect.IsEnabled,
                        Parameters = parameters is null ? effect.Parameters : EffectScriptParameterBinder.Bind(
                            EffectScriptParser.Parse(effect.Source), effect.Parameters.SetItems(parameters))
                    }, token);
                return index is { } position ? ProjectEditingOperations.MoveEffectInstance(document, clipId, effectId, position, token) : document;
            }, token), source, cancellationToken);
        return Result(new { clipId, effect = EffectSummary(updated.Layers.Single(layer => layer.Id == clipId).Effects.Single(effect => effect.Id == effectId)) });
    }

    private static McpToolResult DeleteEffect(WorkbenchSession session, JsonElement arguments)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var effectId = GuidArgument(arguments, "effectId");
        session.Editor.RemoveEffectInstance(clipId, effectId);
        return Result(new { clipId, effectId });
    }

    private static McpToolResult MoveEffectRow(WorkbenchSession session, JsonElement arguments)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var row = Object<TimelineEffectRowIdentity>(arguments, "row");
        var before = arguments.TryGetProperty("before", out _) ? Object<TimelineEffectRowIdentity>(arguments, "before") : null;
        session.Editor.MoveTimelineEffectRow(clipId, row, before);
        return Result(new { clipId, rows = FindClip(session, clipId).EffectRowOrder });
    }

    private static McpToolResult SetKeyframe(WorkbenchSession session, JsonElement arguments)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var target = ReadAnimationTarget(arguments);
        var time = Time(arguments, "time");
        var value = Object<AnimationValue>(arguments, "value");
        var interpolation = arguments.TryGetProperty("interpolation", out _) ? EnumArgument<KeyframeInterpolation>(arguments, "interpolation") : KeyframeInterpolation.LINEAR;
        var exponent = arguments.TryGetProperty("exponent", out _) ? FiniteNumber(arguments, "exponent") : 1;
        session.Editor.SetKeyframe(clipId, target, new(time, value, interpolation) { Exponent = exponent });
        return Result(new { clipId, target, time });
    }

    private static McpToolResult DeleteKeyframe(WorkbenchSession session, JsonElement arguments)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var target = ReadAnimationTarget(arguments);
        var time = Time(arguments, "time");
        var clip = FindClip(session, clipId);
        var track = clip.Tracks.FirstOrDefault(value => value.Target == target);
        if (track is null || !track.Keyframes.Any(frame => frame.Time == time))
        {
            throw new McpOperationException("not_found", "No native keyframe matches this target and time.");
        }
        var frames = track.Keyframes.Where(frame => frame.Time != time).ToImmutableArray();
        if (frames.IsEmpty && track.Transforms.IsEmpty)
        {
            session.Editor.ClearAnimationTracks([clipId], target);
        }
        else
        {
            session.Editor.UpdateLayer(clipId, layer => layer with { Tracks = layer.Tracks.Replace(track, track with { Keyframes = frames }) });
        }
        return Result(new { clipId, target, time });
    }

    private static McpToolResult ClearAnimation(WorkbenchSession session, JsonElement arguments)
    {
        var clipIds = GuidArray(arguments, "clipIds");
        if (arguments.TryGetProperty("target", out _))
        {
            session.Editor.ClearAnimationTracks(clipIds, ReadAnimationTarget(arguments));
        }
        else
        {
            session.Editor.ClearAnimationTracks(clipIds);
        }
        return Result(new { clipIds });
    }

    private static McpToolResult SetAnimationTransform(WorkbenchSession session, JsonElement arguments)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var target = ReadAnimationTarget(arguments);
        var existingId = OptionalGuid(arguments, "operationId");
        var id = existingId ?? Guid.NewGuid();
        var track = FindClip(session, clipId).Tracks.FirstOrDefault(value => value.Target == target);
        if (existingId.HasValue && (track is null || !track.Transforms.Any(value => value.Id == id)))
        {
            throw Missing("Transform operation", id);
        }
        var initial = arguments.TryGetProperty("initialValue", out _) ? Object<AnimationValue>(arguments, "initialValue") :
            track?.InitialValue ?? throw Invalid("Supply initialValue when creating an ordered animation track.");
        var operation = new AnimationTransformOperation(id, Time(arguments, "start"), Time(arguments, "end"),
            Object<AnimationValue>(arguments, "value"), arguments.TryGetProperty("acceleration", out _) ? FiniteNumber(arguments, "acceleration") : 1);
        session.Editor.SetAnimationTransform(clipId, target, initial, operation,
            arguments.TryGetProperty("index", out _) ? Integer(arguments, "index") : null);
        return Result(new { clipId, target, operationId = id });
    }

    private static McpToolResult DeleteAnimationTransform(WorkbenchSession session, JsonElement arguments)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var target = ReadAnimationTarget(arguments);
        var id = GuidArgument(arguments, "operationId");
        session.Editor.RemoveAnimationTransform(clipId, target, id);
        return Result(new { clipId, target, operationId = id });
    }

    private static AnimationTrackTarget ReadAnimationTarget(JsonElement arguments) => Object<AnimationTrackTarget>(arguments, "target");

    private static (string Source, string Name) ResolveEffectPreset(WorkbenchSession session, string id)
    {
        var builtin = BuiltinEffectScripts.Templates.FirstOrDefault(template => template.Script.Id == id);
        if (builtin is not null)
        {
            return (builtin.Source, builtin.Script.Id);
        }
        var preset = Guid.TryParse(id, out var presetId) ? session.EffectScriptLibrary.Snapshot.Presets
            .FirstOrDefault(value => value.Id == presetId) : null;
        return preset is not null ? (preset.Source, preset.Name) : throw new McpOperationException("not_found", $"Effect preset '{id}' was not found.");
    }

    private static ImmutableDictionary<string, EffectScriptParameterValue>? ReadEffectParameters(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("parameters", out var value))
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("parameters must map names to effect script literals.");
        }
        var parameters = ImmutableDictionary.CreateBuilder<string, EffectScriptParameterValue>(StringComparer.Ordinal);
        foreach (var parameter in value.EnumerateObject())
        {
            if (parameter.Value.ValueKind != JsonValueKind.String || parameters.ContainsKey(parameter.Name))
            {
                throw Invalid("parameters must contain unique names and string literals.");
            }
            parameters.Add(parameter.Name, EffectScriptParameterValue.Parse(parameter.Value.GetString()!));
        }
        return parameters.ToImmutable();
    }

    private static object EffectSummary(EffectInstance effect) => new
    {
        effect.Id, effect.Name, effect.Source, effect.Start, effect.End, effect.IsEnabled, effect.TargetContext,
        parameters = effect.Parameters.ToDictionary(pair => pair.Key, pair => pair.Value.ToSource(), StringComparer.Ordinal)
    };

    private static object Choice(EffectScriptParameterChoice choice) => new { choice.Label, value = choice.Value.ToSource() };

    private static ProjectLayer FindClip(WorkbenchSession session, Guid id) =>
        session.ClipIndex.TryGetClip(id, out var clip) ? clip : throw Missing("Clip", id);
}
