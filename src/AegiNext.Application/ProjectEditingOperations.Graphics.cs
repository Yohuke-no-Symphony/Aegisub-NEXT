using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Create images or shapes on the preferred track. When conflicts occur, add adjacent tracks above them to maintain the integrity of the entire action.</summary>
    public static GraphicClipCreationResult CreateGraphicClip(ProjectDocument document, ProjectLayer clip, Guid? preferredTrackId = null)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Kind is not (LayerKind.IMAGE or LayerKind.SHAPE))
        {
            throw new ArgumentException("Only clips of images or shapes can be created.", nameof(clip));
        }
        var target = preferredTrackId ?? document.Tracks.FirstOrDefault()?.Id;
        var trackIndex = target is { } targetId ? TrackIndex(document, targetId) : 0;
        Guid? created = null;
        var tracks = document.Tracks;
        if (target is null || document.Layers.Any(layer => layer.TrackId == target && layer.Start < clip.End && clip.Start < layer.End))
        {
            var track = new ProjectTrack { Name = GraphicTrackName(clip.Name) };
            tracks = tracks.Insert(trackIndex, track);
            target = track.Id;
            created = track.Id;
        }
        var added = clip with { TrackId = target.Value };
        var result = Verified(document with { Tracks = tracks, Layers = document.Layers.Add(added) });
        return new(result, added.Id, added.TrackId, created);
    }

    /// <summary>Replace the materials and playback parameters of individual image clips, while retaining the rectangular trim, appearance, transform, and timing.</summary>
    public static ProjectDocument ReplaceImageAsset(ProjectDocument document, Guid clipId, Guid assetId, ImagePlayback? playback = null)
    {
        return EditGraphicClip(document, clipId, layer => layer.Image is { } image
            ? layer with { Image = image with { AssetId = assetId, Playback = playback } }
            : throw new InvalidOperationException("The selected clip is not an image."));
    }

    /// <summary>The timing of the other clip is matched; only the synchronization interval is adjusted, while the image rate and the initial phase of the source remain unchanged.</summary>
    public static ProjectDocument MatchGraphicClipTiming(ProjectDocument document, Guid clipId, Guid referenceClipId)
    {
        ProjectValidator.Validate(document);
        var reference = document.Layers.FirstOrDefault(layer => layer.Id == referenceClipId)
            ?? throw new KeyNotFoundException("The reference clip does not exist.");
        return EditGraphicClip(document, clipId, layer => LayerAnimationTiming.Retime(layer, reference.Start, reference.End, TimelineEditMode.STRETCH));
    }

    /// <summary>Convert the parameterized graph into a free path with the same local coordinates; retain the clip transform and animation.</summary>
    public static ProjectDocument ConvertShapeToPath(ProjectDocument document, Guid clipId)
    {
        return EditGraphicClip(document, clipId, layer => layer.Shape is { } shape
            ? shape.Kind == ShapeKind.PATH ? layer : layer with { Shape = shape with { Kind = ShapeKind.PATH, Path = ShapeGeometry.CreatePath(shape) } }
            : throw new InvalidOperationException("The selected clip does not have a defined shape."));
    }

    /// <summary>Commit the complete shape geometry draft. Illegal contours or parameters do not change the document.</summary>
    public static ProjectDocument UpdateShapeGeometry(ProjectDocument document, Guid clipId, LayerShape shape)
    {
        ProjectValidator.ValidateLayerShape(shape);
        return EditGraphicClip(document, clipId, layer => layer.Shape is not null ? layer with { Shape = shape }
            : throw new InvalidOperationException("The selected clip does not have a defined shape."));
    }

    /// <summary>Commit the draft of the image trimming, maintaining the target size and transform.</summary>
    public static ProjectDocument SetImageCrop(ProjectDocument document, Guid clipId, NormalizedImageCrop crop)
    {
        ProjectValidator.ValidateImageCrop(crop);
        return EditGraphicClip(document, clipId, layer => layer.Image is { } image ? layer with { Image = image with { Crop = crop } }
            : throw new InvalidOperationException("The selected clip is not an image."));
    }

    /// <summary>The draft of the image submission has been committed. In static mode, no playback configuration is used.</summary>
    public static ProjectDocument SetImagePlayback(ProjectDocument document, Guid clipId, ImagePlayback? playback)
    {
        return EditGraphicClip(document, clipId, layer => layer.Image is { } image ? layer with { Image = image with { Playback = playback } }
            : throw new InvalidOperationException("The selected clip is not an image."));
    }

    private static ProjectDocument EditGraphicClip(ProjectDocument document, Guid clipId, Func<ProjectLayer, ProjectLayer> edit)
    {
        ProjectValidator.Validate(document);
        var layer = document.Layers.FirstOrDefault(value => value.Id == clipId)
            ?? throw new KeyNotFoundException("The clip does not exist.");
        if (layer.Kind is not (LayerKind.IMAGE or LayerKind.SHAPE))
        {
            throw new InvalidOperationException("The selected clip is not a picture or shape.");
        }
        var changed = edit(layer);
        return changed == layer ? document : Verified(document with { Layers = document.Layers.Replace(layer, changed) });
    }

    private static string GraphicTrackName(string? name)
    {
        if (name is null)
        {
            return "Graphics";
        }
        var clean = new string(name.Where(character => !char.IsControl(character)).ToArray()).Trim();
        if (clean.Length == 0)
        {
            return "Graphics";
        }
        if (clean.Length <= 128)
        {
            return clean;
        }
        return clean[..(char.IsHighSurrogate(clean[127]) ? 127 : 128)];
    }
}
