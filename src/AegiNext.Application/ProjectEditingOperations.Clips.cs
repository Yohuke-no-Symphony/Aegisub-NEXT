using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Trim two complete subtitle clips along the playhead. If the time does not lie within the clip, return to the original project.</summary>
    public static ProjectDocument SplitSubtitleClip(ProjectDocument document, Guid subtitleId, MediaTime playhead)
    {
        ProjectValidator.Validate(document);
        var subtitleIndex = SubtitleIndex(document, subtitleId);
        var subtitle = document.Subtitles[subtitleIndex];
        if (playhead <= subtitle.Start || playhead >= subtitle.End)
        {
            return document;
        }

        var layer = SubtitleLayer(document.Layers, subtitleId);
        var layerIndex = document.Layers.IndexOf(layer);
        var rangeIds = subtitle.AnimationRanges.ToDictionary(range => range.Id, _ => Guid.NewGuid());
        var right = CloneSubtitleClipContent(subtitle, Guid.NewGuid(), rangeIds) with { Start = playhead };
        var rightLayer = CloneClipLayer(layer, right.Id, right.Id, rangeIds, MediaTime.Zero);
        return Verified(document with
        {
            Subtitles = document.Subtitles.SetItem(subtitleIndex, subtitle with { End = playhead }).Insert(subtitleIndex + 1, right),
            Layers = document.Layers.SetItem(layerIndex, LayerAnimationTiming.Retime(layer, layer.Start, playhead, TimelineEditMode.CROP))
                .Insert(layerIndex + 1, LayerAnimationTiming.Retime(rightLayer, playhead, layer.End, TimelineEditMode.CROP))
        });
    }

    /// <summary>Translate the absolute time of the selected subtitle, shape, and image; all members should be prepared for the next validate, while retaining the relative content clock.</summary>
    public static ProjectDocument ShiftClips(ProjectDocument document, IReadOnlyCollection<Guid> layerIds, MediaTime offset)
    {
        ProjectValidator.Validate(document);
        var selected = SelectClipLayers(document, layerIds);
        if (selected.IsEmpty || offset == MediaTime.Zero)
        {
            return document;
        }

        if (selected.Any(layer => layer.Start + offset < MediaTime.Zero))
        {
            throw new InvalidDataException("Clips cannot be moved before the start of the project.");
        }

        var selection = selected.Select(layer => layer.Id).ToHashSet();
        var subtitles = selected.Where(layer => layer.SubtitleId.HasValue).Select(layer => layer.SubtitleId!.Value).ToHashSet();
        return Verified(document with
        {
            Subtitles = document.Subtitles.Select(line => subtitles.Contains(line.Id)
                ? line with { Start = line.Start + offset, End = line.End + offset } : line).ToImmutableArray(),
            Layers = MapTrackLayers(document.Layers, layer => selection.Contains(layer.Id)
                ? layer with { Start = layer.Start + offset, End = layer.End + offset } : layer)
        });
    }

    /// <summary>Capture clips, subtitle lines, and source tracks in the specified order of synthesis. Use the designated track or main selected clip track as the basis for duplication.</summary>
    public static ClipClipboardContent CaptureClips(ProjectDocument document, IReadOnlyCollection<Guid> layerIds, Guid primaryId,
        Guid? referenceTrackId = null)
    {
        ProjectValidator.Validate(document);
        var selected = SelectClipLayers(document, layerIds);
        if (selected.IsEmpty || selected.All(layer => layer.Id != primaryId))
        {
            throw new ArgumentException("Replication requires a non-empty set of clips and a main selection within it.", nameof(primaryId));
        }

        var subtitles = selected.Where(layer => layer.SubtitleId.HasValue).Select(layer => layer.SubtitleId!.Value).ToHashSet();
        var lines = document.Subtitles.Where(line => subtitles.Contains(line.Id)).ToImmutableArray();
        if (referenceTrackId is { } reference)
        {
            TrackIndex(document, reference);
        }
        else
        {
            referenceTrackId = selected.Single(clip => clip.Id == primaryId).TrackId;
        }

        var tagIds = lines.Where(line => line.ColorTagId.HasValue).Select(line => line.ColorTagId!.Value).ToHashSet();
        var speakerIds = lines.Select(line => line.SpeakerId).ToHashSet();
        return new(document.Id, primaryId, selected.Min(layer => layer.Start), selected,
            lines, document.Tracks.Select(track => track.Id).ToImmutableArray(), referenceTrackId)
        {
            ColorTags = document.ColorTags.Where(tag => tagIds.Contains(tag.Id)).ToImmutableArray(),
            Speakers = document.Speakers.Where(speaker => speakerIds.Contains(speaker.Id)).ToImmutableArray()
        };
    }

    /// <summary>Align the earliest starting point with the specified time. Keep the original track or freeze the source track to match the target track. Any instances of crossing boundaries or collisions will be rejected.</summary>
    public static ClipPasteResult PasteClips(ProjectDocument document, ClipClipboardContent content, MediaTime start,
        Guid? targetTrackId = null)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfLessThan(start, MediaTime.Zero);
        var mappedLayers = ValidateClipClipboard(document, content, targetTrackId);
        var colorTags = document.ColorTags.ToBuilder();
        var colorTagIds = ImportColorTags(colorTags, content.ColorTags);

        var offset = start - content.EarliestStart;
        var subtitleIds = content.Subtitles.ToDictionary(line => line.Id, _ => Guid.NewGuid());
        var rangeIds = content.Subtitles.ToDictionary(line => line.Id,
            line => line.AnimationRanges.ToDictionary(range => range.Id, _ => Guid.NewGuid()));
        var layerIds = content.Layers.ToDictionary(layer => layer.Id,
            layer => layer.SubtitleId is { } subtitleId && layer.Id == subtitleId ? subtitleIds[subtitleId] : Guid.NewGuid());
        var subtitles = content.Subtitles.Select(line => CloneSubtitleClipContent(line, subtitleIds[line.Id], rangeIds[line.Id]) with
        {
            Start = line.Start + offset, End = line.End + offset,
            ColorTagId = line.ColorTagId is { } tagId ? colorTagIds[tagId] : null
        }).ToImmutableArray();
        var layers = mappedLayers.Select(layer => layer.SubtitleId is { } subtitleId
            ? CloneClipLayer(layer, layerIds[layer.Id], subtitleIds[subtitleId], rangeIds[subtitleId], offset)
            : CloneClipLayer(layer, layerIds[layer.Id], null, null, offset)).ToImmutableArray();
        var result = Verified(document with
        {
            Subtitles = document.Subtitles.AddRange(subtitles),
            ColorTags = colorTags.Count == document.ColorTags.Length ? document.ColorTags : colorTags.ToImmutable(),
            Speakers = ImportSpeakers(document.Speakers, content.Speakers),
            Layers = document.Layers.AddRange(layers)
        });
        return new(result, layers.Select(layer => layer.Id).ToImmutableArray(), layerIds[content.PrimaryId]);
    }

    /// <summary>Delete all selected subtitles, shapes, and images. Also, clear the subtitle lines accordingly. Do not delete resources that can be used for undo operations or other clips.</summary>
    public static ProjectDocument RemoveClips(ProjectDocument document, IReadOnlyCollection<Guid> layerIds)
    {
        ProjectValidator.Validate(document);
        var selected = SelectClipLayers(document, layerIds);
        if (selected.IsEmpty)
        {
            return document;
        }

        var selection = selected.Select(layer => layer.Id).ToHashSet();
        var subtitles = selected.Where(layer => layer.SubtitleId.HasValue).Select(layer => layer.SubtitleId!.Value).ToHashSet();
        return Verified(document with
        {
            Subtitles = document.Subtitles.Where(line => !subtitles.Contains(line.Id)).ToImmutableArray(),
            Layers = RemoveSelectedClipLayers(document.Layers, selection)
        });
    }

    private static ImmutableArray<ProjectLayer> SelectClipLayers(ProjectDocument document, IReadOnlyCollection<Guid> layerIds)
    {
        ArgumentNullException.ThrowIfNull(layerIds);
        var selection = layerIds.ToHashSet();
        var layers = new ProjectClipIndex(document).LayersInDrawingOrder.Where(layer => selection.Contains(layer.Id)).ToImmutableArray();
        if (layers.Length != selection.Count)
        {
            throw new KeyNotFoundException("The selected clip does not exist.");
        }

        foreach (var layer in layers)
        {
            RequireSupportedClip(layer);
        }

        return layers;
    }

    private static void RequireSupportedClip(ProjectLayer layer)
    {
        if (layer.Kind is not (LayerKind.SUBTITLE or LayerKind.SHAPE or LayerKind.IMAGE))
        {
            throw new InvalidOperationException("Clip operations only support subtitles, shapes, and images.");
        }
    }

    private static ImmutableArray<ProjectLayer> ValidateClipClipboard(ProjectDocument document, ClipClipboardContent content,
        Guid? targetTrackId)
    {
        if (content.SourceProjectId != document.Id)
        {
            throw new InvalidOperationException("The clip clipboard can only be pasted into the source project.");
        }

        if (content.Layers.IsDefaultOrEmpty || content.Subtitles.IsDefault ||
            content.Layers.Any(layer => layer is null) || content.Subtitles.Any(line => line is null) ||
            !content.Layers.Any(layer => layer.Id == content.PrimaryId))
        {
            throw new InvalidDataException("The content of the clip or the main selection is invalid.");
        }

        var layers = targetTrackId is { } target
            ? MapClipboardTracks(document, content, target) : content.Layers;
        ProjectValidator.Validate(document with { Layers = layers, Subtitles = content.Subtitles, ColorTags = content.ColorTags,
            Speakers = ImportSpeakers(document.Speakers, content.Speakers) });
        foreach (var layer in layers)
        {
            RequireSupportedClip(layer);
        }

        var referenced = content.Layers.Where(layer => layer.SubtitleId.HasValue).Select(layer => layer.SubtitleId!.Value).ToHashSet();
        if (referenced.Count != content.Subtitles.Length || content.Subtitles.Any(line => !referenced.Contains(line.Id)) ||
            content.EarliestStart != content.Layers.Min(layer => layer.Start))
        {
            throw new InvalidDataException("The subtitle reference or starting point of the clip is invalid.");
        }

        return layers;
    }

    private static ImmutableArray<ProjectLayer> MapClipboardTracks(ProjectDocument document, ClipClipboardContent content,
        Guid targetTrackId)
    {
        var targetIndex = TrackIndex(document, targetTrackId);
        if (content.SourceTrackIds.IsDefaultOrEmpty || content.SourceTrackIds.Any(id => id == Guid.Empty) ||
            content.SourceTrackIds.Distinct().Count() != content.SourceTrackIds.Length)
        {
            throw new InvalidDataException("Cross-track pasting requires a complete and unique sequence of source tracks.");
        }

        var sourceIndices = content.SourceTrackIds.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index);
        var referenceTrackId = content.ReferenceTrackId ?? content.Layers.Single(clip => clip.Id == content.PrimaryId).TrackId;
        if (!sourceIndices.TryGetValue(referenceTrackId, out var anchorIndex) ||
            content.Layers.Any(clip => !sourceIndices.ContainsKey(clip.TrackId)))
        {
            throw new InvalidDataException("The source track of the clip clipboard or the reference track is not in the captured track sequence.");
        }

        return content.Layers.Select(clip =>
        {
            var mappedIndex = targetIndex + sourceIndices[clip.TrackId] - anchorIndex;
            if (mappedIndex < 0 || mappedIndex >= document.Tracks.Length)
            {
                throw new InvalidOperationException("The track range for pasting clips exceeds the current track.");
            }

            return clip with { TrackId = document.Tracks[mappedIndex].Id };
        }).ToImmutableArray();
    }

    private static SubtitleLine CloneSubtitleClipContent(SubtitleLine line, Guid id, Dictionary<Guid, Guid> rangeIds)
    {
        return line with
        {
            Id = id,
            AnimationRanges = SubtitleAnimationRangeEditing.Clone(line.AnimationRanges, rangeIds),
            Karaoke = line.Karaoke.Select(clip => clip with { Id = Guid.NewGuid() }).ToImmutableArray(),
            InactiveKaraoke = line.InactiveKaraoke.Select(clip => clip with { Id = Guid.NewGuid() }).ToImmutableArray()
        };
    }

    private static ProjectLayer CloneClipLayer(ProjectLayer layer, Guid id, Guid? subtitleId,
        Dictionary<Guid, Guid>? rangeIds, MediaTime offset)
    {
        var maskIds = layer.Mask is VectorClipMask vector
            ? vector.Contours.SelectMany(contour => contour.Nodes.Select(node => node.Id).Prepend(contour.Id))
                .ToDictionary(identity => identity, _ => Guid.NewGuid())
            : new Dictionary<Guid, Guid>();
        var mask = layer.Mask is VectorClipMask source ? source with
        {
            Contours = source.Contours.Select(contour => contour with
            {
                Id = maskIds[contour.Id],
                Nodes = contour.Nodes.Select(node => node with { Id = maskIds[node.Id] }).ToImmutableArray()
            }).ToImmutableArray()
        } : layer.Mask;

        var instanceIds = new Dictionary<Guid, Guid>();
        var effects = CloneEffectInstances(layer.Effects, rangeIds, instanceIds);
        return layer with
        {
            Id = id, SubtitleId = subtitleId,
            Start = layer.Start + offset, End = layer.End + offset, Mask = mask,
            Effects = effects,
            EffectRowOrder = RemapEffectRowOrder(layer.EffectRowOrder, rangeIds, maskIds, instanceIds),
            Tracks = layer.Tracks.Select(track => track with
            {
                Target = track.Target with
                {
                    NodeId = track.Target.NodeId is { } nodeId ? maskIds[nodeId] : null,
                    TextRangeId = track.Target.TextRangeId is { } rangeId ? rangeIds![rangeId] : null
                },
                Transforms = track.Transforms.Select(operation => operation with { Id = Guid.NewGuid() }).ToImmutableArray()
            }).ToImmutableArray()
        };
    }

    private static ImmutableArray<ProjectLayer> RemoveSelectedClipLayers(ImmutableArray<ProjectLayer> layers, HashSet<Guid> selection)
    {
        return layers.Where(layer => !selection.Contains(layer.Id)).ToImmutableArray();
    }
}
