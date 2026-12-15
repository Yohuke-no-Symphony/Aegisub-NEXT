using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Delete the closed mask node as a stable node; empty outlines and the last mask track are cleared in the same transaction.</summary>
    public void RemoveClipMaskNode(Guid layerId, Guid nodeId)
    {
        EditClipMaskTopology(layerId, nodeId, ClipMaskTopologyEditing.RemoveNode, "Remove clip mask node");
    }

    /// <summary>Delete the closed mask contour according to the stable contour identity; finally, the contour and mask track are cleared in the same transaction.</summary>
    public void RemoveClipMaskContour(Guid layerId, Guid contourId)
    {
        EditClipMaskTopology(layerId, contourId, ClipMaskTopologyEditing.RemoveContour, "Remove clip mask contour");
    }

    private void EditClipMaskTopology(Guid layerId, Guid identity,
        Func<VectorClipMask, Guid, VectorClipMask?> edit, string label)
    {
        Apply(label, document =>
        {
            var layer = FindLayer(document.Layers, layerId);
            RequireSubtitleMaskTarget(document, layer);
            if (layer.Mask is not VectorClipMask vector)
            {
                throw new InvalidOperationException("Only the closed free path mask can be used to delete nodes or contours.");
            }

            if (ClipMaskAnimation.IsTopologyLocked(layer))
            {
                throw new InvalidOperationException("The mask topology cannot be changed when there is a track deformation. Please clear the track first before changing the node deformation.");
            }

            var mask = edit(vector, identity);
            var next = layer with
            {
                Mask = mask,
                Tracks = mask is null ? layer.Tracks.Where(track => !AnimationPropertyMetadata.IsMaskProperty(track.Property)).ToImmutableArray() : layer.Tracks
            };
            return document with
            {
                Layers = MapLayers(document.Layers, value => value.Id == layerId ? next : value)
            };
        });
    }
}
