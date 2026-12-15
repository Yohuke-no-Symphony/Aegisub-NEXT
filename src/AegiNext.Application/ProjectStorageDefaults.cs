using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Retains the common semantics of omitted fields in old projects for reflection and source-generation constructors.</summary>
internal static class ProjectStorageDefaults
{
    internal static ProjectDocument Restore(ProjectDocument document, JsonElement root)
    {
        var timeline = root.TryGetProperty("timelineViewState", out var timelineJson)
            ? RestoreTimeline(document.TimelineViewState, timelineJson) : new TimelineViewState();
        return document with
        {
            Version = ProjectDocument.CURRENT_VERSION,
            ColorTags = Has(root, "colorTags") ? document.ColorTags : [],
            Speakers = Has(root, "speakers") ? document.Speakers : [],
            TimelineViewState = timeline!,
            Tracks = Map(document.Tracks, root, "tracks", static (track, item) => !Has(item, "autoApplyStyle")
                ? track with { AutoApplyStyle = true } : track),
            Layers = Map(document.Layers, root, "layers", RestoreLayer),
            Subtitles = Map(document.Subtitles, root, "subtitles", RestoreSubtitle),
            Presets = Map(document.Presets, root, "presets", static (preset, item) => preset with
            {
                Tracks = Map(preset.Tracks, item, "tracks", RestoreTrack)
            })
        };
    }

    internal static ProjectLayer RestoreLayer(ProjectLayer layer, JsonElement item)
    {
        return layer with
        {
            EffectRowOrder = Has(item, "effectRowOrder") ? layer.EffectRowOrder : [],
            Tracks = Map(layer.Tracks, item, "tracks", RestoreTrack),
            Transform = layer.Transform is not null && item.TryGetProperty("transform", out var transform)
                ? RestoreTransform(layer.Transform, transform) : layer.Transform!
        };
    }

    internal static LayerTransform RestoreTransform(LayerTransform transform, JsonElement item)
    {
        return !Has(item, "perspectiveDistance")
            ? transform with { PerspectiveDistance = SceneProjection.DEFAULT_DISTANCE } : transform;
    }

    private static SubtitleLine RestoreSubtitle(SubtitleLine cue, JsonElement item)
    {
        return cue with
        {
            StyleName = Has(item, "styleName") ? cue.StyleName : "Default",
            InactiveKaraoke = Has(item, "inactiveKaraoke") ? cue.InactiveKaraoke : [],
            KaraokeStyleSpans = Has(item, "karaokeStyleSpans") ? cue.KaraokeStyleSpans : [],
            AnimationRanges = Has(item, "animationRanges")
                ? Map(cue.AnimationRanges, item, "animationRanges", static (range, json) => !Has(json, "perspectiveDistance")
                    ? range with { PerspectiveDistance = SceneProjection.DEFAULT_DISTANCE } : range) : []
        };
    }

    private static TimelineViewState? RestoreTimeline(TimelineViewState? value, JsonElement item)
    {
        return value is null || item.ValueKind != JsonValueKind.Object ? value : value with
        {
            CollapsedTrackIds = Has(item, "collapsedTrackIds") ? value.CollapsedTrackIds : [],
            CollapsedAnimationRows = Has(item, "collapsedAnimationRows") ? value.CollapsedAnimationRows : [],
            ExpandedAnimationClips = Has(item, "expandedAnimationClips") ? value.ExpandedAnimationClips : []
        };
    }

    internal static AnimationTrack RestoreTrack(AnimationTrack track, JsonElement item)
    {
        return track with
        {
            Transforms = Has(item, "transforms")
                ? Map(track.Transforms, item, "transforms", static (operation, json) =>
                    operation.Curve is { } curve && json.TryGetProperty("curve", out var curveJson)
                        ? operation with { Curve = RestoreCurve(curve, curveJson) } : operation)
                : [],
            Keyframes = Map(track.Keyframes, item, "keyframes", RestoreKeyframe)
        };
    }

    private static Keyframe RestoreKeyframe(Keyframe keyframe, JsonElement item)
    {
        return keyframe with
        {
            Exponent = Has(item, "exponent") ? keyframe.Exponent : 1,
            ComponentCurves = Has(item, "componentCurves")
                ? Map(keyframe.ComponentCurves, item, "componentCurves", static (curve, json) =>
                    curve is null ? null : RestoreCurve(curve, json)) : []
        };
    }

    private static AnimationCurve RestoreCurve(AnimationCurve curve, JsonElement item) =>
        Has(item, "exponent") ? curve : curve with { Exponent = 1 };

    private static bool Has(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out _);

    private static ImmutableArray<T> Map<T>(ImmutableArray<T> values, JsonElement parent, string name,
        Func<T, JsonElement, T> restore)
    {
        if (values.IsDefaultOrEmpty || !parent.TryGetProperty(name, out var document) ||
            document.ValueKind != JsonValueKind.Array)
        {
            return values;
        }

        using var children = document.EnumerateArray();
        var result = ImmutableArray.CreateBuilder<T>(values.Length);
        foreach (var value in values)
        {
            if (!children.MoveNext())
            {
                throw new JsonException($"The {name} collection did not match its JSON source.");
            }

            result.Add(value is null ? value : restore(value, children.Current));
        }

        return result.MoveToImmutable();
    }
}
