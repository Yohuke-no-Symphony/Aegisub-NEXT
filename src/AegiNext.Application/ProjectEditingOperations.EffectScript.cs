using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Compile and compose the target clips along with their tracks on the frozen snapshots. Cancel or avoid releasing any results if either of the targets fails.</summary>
    public static ProjectDocument ApplyEffectScript(ProjectDocument document, IReadOnlyCollection<Guid> layerIds,
        EffectScript script, CancellationToken cancellationToken = default)
    {
        return ApplyEffectScript(document, layerIds, script, null, cancellationToken);
    }

    /// <summary>Apply the script based on the complete text range and visual context; limit the scope to individual subtitles. Cancel or diagnose failed attempts, and do not publish any incomplete results.</summary>
    public static ProjectDocument ApplyEffectScript(ProjectDocument document, IReadOnlyCollection<Guid> layerIds,
        EffectScript script, AnimationTrackTarget? targetContext, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layerIds);
        ArgumentNullException.ThrowIfNull(script);
        cancellationToken.ThrowIfCancellationRequested();
        ProjectValidator.Validate(document);
        if (targetContext is { } context)
        {
            try
            {
                SubtitleAnimationTargetValidation.ValidateIdentity(context);
            }
            catch (InvalidDataException error)
            {
                throw new EffectScriptException(error.Message, innerException: error);
            }
            if (context.NodeId.HasValue)
            {
                throw new EffectScriptException("The script context only specifies the text range and visual state. The mask node is determined by the script selector.");
            }
        }
        var remaining = layerIds.ToHashSet();
        if (targetContext?.TextRangeId.HasValue == true && remaining.Count != 1)
        {
            throw new EffectScriptException("The text range script must be applied to a subtitle clip.");
        }
        if (remaining.Count == 0)
        {
            return document;
        }
        var subtitles = document.Subtitles.ToDictionary(line => line.Id);
        var subtitlesChanged = false;
        var layers = MapTrackLayers(document.Layers, layer =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!remaining.Remove(layer.Id))
            {
                return layer;
            }
            var subtitle = layer.SubtitleId is { } id ? subtitles[id] : null;
            var compilation = EffectScriptComposer.ComposeTarget(script, layer, subtitle?.Style, targetContext, subtitle);
            cancellationToken.ThrowIfCancellationRequested();
            if (compilation.Subtitle is { } updated && updated != subtitle)
            {
                subtitles[updated.Id] = updated;
                subtitlesChanged = true;
            }
            var prepared = compilation.PreparedLayer ?? layer;
            return compilation.Tracks == prepared.Tracks ? prepared : prepared with { Tracks = compilation.Tracks };
        });
        if (remaining.Count > 0)
        {
            throw new KeyNotFoundException("The layer does not exist.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        var result = layers == document.Layers && !subtitlesChanged ? document : document with
        {
            Layers = layers,
            Subtitles = subtitlesChanged ? document.Subtitles.Select(line => subtitles[line.Id]).ToImmutableArray() : document.Subtitles
        };
        ProjectValidator.Validate(result);
        return result;
    }
}
