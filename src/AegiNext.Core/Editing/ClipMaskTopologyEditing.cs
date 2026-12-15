using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>Edit the close mask topology while maintaining a stable identity; empty contours do not enter the persistent model, and the fixed transform and other geometries remain unchanged.</summary>
public static class ClipMaskTopologyEditing
{
    /// <summary>Deleting a node; When the last node of a contour is removed, the entire contour is deleted. When the last contour is removed, an empty mask is returned.</summary>
    public static VectorClipMask? RemoveNode(VectorClipMask mask, Guid nodeId)
    {
        ArgumentNullException.ThrowIfNull(mask);
        for (var contourIndex = 0; contourIndex < mask.Contours.Length; contourIndex++)
        {
            var contour = mask.Contours[contourIndex];
            for (var nodeIndex = 0; nodeIndex < contour.Nodes.Length; nodeIndex++)
            {
                if (contour.Nodes[nodeIndex].Id != nodeId)
                {
                    continue;
                }

                return contour.Nodes.Length == 1 ? RemoveContourAt(mask, contourIndex) : mask with
                {
                    Contours = mask.Contours.SetItem(contourIndex, contour with { Nodes = contour.Nodes.RemoveAt(nodeIndex) })
                };
            }
        }

        throw new KeyNotFoundException($"Mask node does not exist: {nodeId}.");
    }

    /// <summary>Delete the specified closed contour; return an empty mask when the last contour is deleted.</summary>
    public static VectorClipMask? RemoveContour(VectorClipMask mask, Guid contourId)
    {
        ArgumentNullException.ThrowIfNull(mask);
        for (var index = 0; index < mask.Contours.Length; index++)
        {
            if (mask.Contours[index].Id == contourId)
            {
                return RemoveContourAt(mask, index);
            }
        }

        throw new KeyNotFoundException($"The mask contour does not exist: {contourId}.");
    }

    private static VectorClipMask? RemoveContourAt(VectorClipMask mask, int index)
    {
        return mask.Contours.Length == 1 ? null : mask with { Contours = mask.Contours.RemoveAt(index) };
    }
}
