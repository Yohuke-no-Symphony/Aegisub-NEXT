using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Highlights the animation tracks of the selected clips, while retaining the static content, motion paths, and word-by-word highlights.</summary>
    public static ProjectDocument ClearAnimationTracks(ProjectDocument document, IReadOnlyCollection<Guid> layerIds)
    {
        ProjectValidator.Validate(document);
        var selection = SelectClipLayers(document, layerIds).Select(layer => layer.Id).ToHashSet();
        return ClearAnimationTracksCore(document, selection, null);
    }

    /// <summary>Completely remove all animation targets with the same properties for the specified layer. This includes all nodes and both types of tracks. Unknown identities will be rejected entirely.</summary>
    public static ProjectDocument ClearAnimationTracks(ProjectDocument document, IReadOnlyCollection<Guid> layerIds,
        AnimationProperty property)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(layerIds);
        if (!AnimationPropertyMetadata.CurrentProperties.Contains(property))
        {
            throw new ArgumentOutOfRangeException(nameof(property));
        }
        var selection = layerIds.ToHashSet();
        if (document.Layers.Count(layer => selection.Contains(layer.Id)) != selection.Count)
        {
            throw new KeyNotFoundException("The layer for which the animation needs to be removed does not exist.");
        }
        return ClearAnimationTracksCore(document, selection, property);
    }

    /// <summary>The animation shows the atomic removal of a complete target, while retaining other text ranges, states, and mask nodes with the same properties.</summary>
    public static ProjectDocument ClearAnimationTracks(ProjectDocument document, IReadOnlyCollection<Guid> layerIds,
        AnimationTrackTarget target)
    {
        ProjectValidator.Validate(document);
        SubtitleAnimationTargetValidation.ValidateIdentity(target);
        var selected = SelectClipLayers(document, layerIds);
        foreach (var layer in selected)
        {
            var subtitle = layer.SubtitleId is { } id ? document.Subtitles[SubtitleIndex(document, id)] : null;
            SubtitleAnimationTargetValidation.Validate(target, subtitle, layer.Mask);
        }

        var selection = selected.Select(layer => layer.Id).ToHashSet();
        var layers = MapTrackLayers(document.Layers, layer => selection.Contains(layer.Id) && layer.Tracks.Any(track => track.Target == target)
            ? layer with { Tracks = layer.Tracks.Where(track => track.Target != target).ToImmutableArray() } : layer);
        return layers == document.Layers ? document : Verified(document with { Layers = layers });
    }

    private static ProjectDocument ClearAnimationTracksCore(ProjectDocument document, HashSet<Guid> selection,
        AnimationProperty? property)
    {
        if (selection.Count == 0)
        {
            return document;
        }
        var layers = MapTrackLayers(document.Layers, layer =>
        {
            if (!selection.Contains(layer.Id) || layer.Tracks.IsEmpty ||
                property is { } selectedProperty && !layer.Tracks.Any(track => track.Property == selectedProperty))
            {
                return layer;
            }
            return layer with
            {
                Tracks = property is { } target
                    ? layer.Tracks.Where(track => track.Property != target).ToImmutableArray() : []
            };
        });
        return layers == document.Layers ? document : Verified(document with { Layers = layers });
    }
}
