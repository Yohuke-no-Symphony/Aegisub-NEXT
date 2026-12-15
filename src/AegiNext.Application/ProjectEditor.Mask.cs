using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Set the subtitle using the stable layer marker for the clip mask, as it can be undone.</summary>
    public void SetClipMask(Guid layerId, ClipMask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        EditClipMask(layerId, mask, "Set clip mask");
    }

    /// <summary>Clear the mask of the specified subtitle clip. This operation is reversible.</summary>
    public void ClearClipMask(Guid layerId)
    {
        EditClipMask(layerId, null, "Clear clip mask");
    }

    /// <summary>Only the track of the node and control handle deformation is cleared, while the overall transform and static geometry of the mask are retained.</summary>
    public void ClearMaskNodeAnimation(Guid layerId)
    {
        UpdateLayer(layerId, layer =>
        {
            RequireSubtitleMaskTarget(snapshot, layer);
            var tracks = layer.Tracks.Where(track => !AnimationPropertyMetadata.IsNodeProperty(track.Property)).ToImmutableArray();
            return tracks.Length == layer.Tracks.Length ? layer : layer with { Tracks = tracks };
        });
    }

    private void EditClipMask(Guid layerId, ClipMask? mask, string label)
    {
        Apply(label, document =>
        {
            var layer = FindLayer(document.Layers, layerId);
            RequireSubtitleMaskTarget(document, layer);

            if (layer.Mask == mask)
            {
                return document;
            }

            return document with
            {
                Layers = MapLayers(document.Layers, value => value.Id == layerId ? value with
                {
                    Mask = mask,
                    Tracks = mask is null ? value.Tracks.Where(track => !AnimationPropertyMetadata.IsMaskProperty(track.Property)).ToImmutableArray() : value.Tracks
                } : value)
            };
        });
    }

    private static void RequireSubtitleMaskTarget(ProjectDocument document, ProjectLayer layer)
    {
        if (layer.Kind != LayerKind.SUBTITLE || layer.SubtitleId is not { } subtitleId ||
            !document.Subtitles.Any(line => line.Id == subtitleId))
        {
            throw new InvalidDataException("Only the SUBTITLE layer with valid subtitle references can be edited in the Clip mask.");
        }
    }

    private static void ValidateMaskTopologyEdits(ProjectDocument previous, ProjectDocument current)
    {
        if (previous.Layers == current.Layers)
        {
            return;
        }

        var originals = previous.Layers
            .Where(ClipMaskAnimation.IsTopologyLocked).ToDictionary(layer => layer.Id);
        if (originals.Count == 0)
        {
            return;
        }

        foreach (var layer in current.Layers)
        {
            if (originals.TryGetValue(layer.Id, out var original) && ClipMaskAnimation.IsTopologyLocked(layer) &&
                !ClipMaskAnimation.HasSameTopology(original.Mask, layer.Mask))
            {
                throw new InvalidOperationException("The mask topology cannot be changed when there is a track deformation. Please clear the track first before changing the node deformation.");
            }
        }
    }

}
