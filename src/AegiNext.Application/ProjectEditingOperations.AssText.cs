using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Atomic commit advanced ASS: Editable text, explicitly rewritten text animations, and masks. The animations and content clocks remain unchanged.</summary>
    public static ProjectDocument ApplyAssTextEdit(ProjectDocument document, Guid subtitleId, AssTextEditResult edited)
    {
        ArgumentNullException.ThrowIfNull(edited);
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        if (edited.Line.Id != subtitleId || edited.Line.Start != document.Subtitles[index].Start || edited.Line.End != document.Subtitles[index].End)
        {
            throw new InvalidDataException("The advanced code results cannot change the subtitle identity or visibility.");
        }
        var previous = SubtitleLayer(document.Layers, subtitleId);
        if (ClipMaskAnimation.IsTopologyLocked(previous) && !ClipMaskAnimation.HasSameTopology(previous.Mask, edited.Mask))
        {
            throw new InvalidOperationException("When there is a node deformation animation, it is not possible to change the mask topology through advanced code. Please first clear the track with node deformations.");
        }
        var next = previous with
        {
            Mask = edited.Mask,
            Tracks = previous.Tracks.Where(track => !AnimationPropertyMetadata.IsMaskProperty(track.Property)).ToImmutableArray().AddRange(edited.MaskTracks)
        };
        if (edited.TextAnimationTracks is { } textTracks)
        {
            next = next with
            {
                Tracks = next.Tracks.Where(track => !AssTextProjection.IsTextAnimationTrack(track)).ToImmutableArray()
                    .AddRange(textTracks.Where(AssTextProjection.IsTextAnimationTrack))
            };
        }
        var line = SubtitleAnimationRangeEditing.RemapTextChange(document.Subtitles[index], edited.Line);
        next = PruneEffectInstanceTargets(SubtitleAnimationRangeEditing.PruneTargets(next, line), line);
        if (line == document.Subtitles[index] && previous.Mask == next.Mask && previous.Tracks.SequenceEqual(next.Tracks) &&
            previous.Effects.SequenceEqual(next.Effects))
        {
            return document;
        }
        return Verified(document with { Subtitles = document.Subtitles.SetItem(index, line), Layers = MapAssLayers(document.Layers, next) });
    }

    private static ImmutableArray<ProjectLayer> MapAssLayers(ImmutableArray<ProjectLayer> layers, ProjectLayer changed)
    {
        return layers.Select(layer => layer.Id == changed.Id ? changed : layer).ToImmutableArray();
    }
}
