using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Only the subtitle specified on the target track will be replaced. An empty selection indicates addition. The caller must check for any losses before committing the snapshot.</summary>
    public static SubtitleBatchResult PrepareSubtitleBatch(ProjectDocument document, Guid trackId,
        IReadOnlyCollection<Guid> replacedSubtitleIds, IReadOnlyList<SubtitleBatchCue> cues,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(replacedSubtitleIds);
        ArgumentNullException.ThrowIfNull(cues);
        cancellationToken.ThrowIfCancellationRequested();
        if (cues.Count == 0)
        {
            throw new ArgumentException("At least one subtitle is required.", nameof(cues));
        }

        var selection = replacedSubtitleIds.ToHashSet();
        if (selection.Count != replacedSubtitleIds.Count)
        {
            throw new ArgumentException("Subtitle IDs must be distinct.", nameof(replacedSubtitleIds));
        }
        var sourceLayers = document.Layers.Where(layer => layer.TrackId == trackId &&
            layer.SubtitleId is { } id && selection.Contains(id)).ToArray();
        if (sourceLayers.Length != selection.Count)
        {
            throw new KeyNotFoundException("Every selected subtitle must exist on the target track.");
        }

        var prepared = sourceLayers.Length == 0 ? document : RemoveClips(document, sourceLayers.Select(layer => layer.Id).ToArray());
        var (lines, tags) = PrepareTaggedSubtitles(prepared.ColorTags, cues, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var result = CreateSubtitleClips(prepared with { ColorTags = tags }, lines, trackId);
        var losses = sourceLayers.Length == 0 ? [] : FindSubtitleLosses(document, sourceLayers, lines, result, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new(result, lines.Select(line => line.Id).ToImmutableArray(), losses);
    }

    private static (SubtitleLine[] Lines, ImmutableArray<SubtitleColorTag> Tags) PrepareTaggedSubtitles(
        ImmutableArray<SubtitleColorTag> tags, IReadOnlyList<SubtitleBatchCue> cues, CancellationToken cancellationToken)
    {
        var existingIds = tags.Select(tag => tag.Id).ToHashSet();
        var uniqueNames = tags.GroupBy(tag => tag.Name, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().Id, StringComparer.Ordinal);
        var definitions = new Dictionary<(string Name, string Hex), SubtitleColorTag>();
        var lines = new SubtitleLine[cues.Count];
        for (var index = 0; index < cues.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cue = cues[index];
            var tagId = cue.ColorTagId;
            if (cue.ColorTagName is { } name)
            {
                if (tagId.HasValue)
                {
                    throw new ArgumentException("Specify either colorTagId or colorTagName.");
                }
                if (cue.ColorHex is { } hex)
                {
                    var key = (name, hex.ToUpperInvariant());
                    if (!definitions.TryGetValue(key, out var template))
                    {
                        template = new() { Name = name, ColorHex = hex };
                        SubtitleColorTagValidator.Validate(template);
                        definitions.Add(key, template);
                    }
                    tagId = template.Id;
                }
                else
                {
                    if (!uniqueNames.TryGetValue(name, out var existing))
                    {
                        throw new ArgumentException("colorTagName must match exactly one project tag. Supply colorTagId or a name and colorHex.");
                    }
                    tagId = existing;
                }
            }
            else if (cue.ColorHex is not null)
            {
                throw new ArgumentException("colorHex requires colorTagName.");
            }
            else if (tagId.HasValue && !existingIds.Contains(tagId.Value))
            {
                throw new KeyNotFoundException("The selected color tag does not exist in this project.");
            }
            lines[index] = new() { Start = cue.Start, End = cue.End, Text = cue.Text, ColorTagId = tagId };
        }

        if (definitions.Count == 0)
        {
            return (lines, tags);
        }
        var target = tags.ToBuilder();
        var mapping = ImportColorTags(target, [.. definitions.Values]);
        for (var index = 0; index < cues.Count; index++)
        {
            if (cues[index].ColorHex is not null)
            {
                lines[index] = lines[index] with { ColorTagId = mapping[lines[index].ColorTagId!.Value] };
            }
        }
        return (lines, target.Count == tags.Length ? tags : target.ToImmutable());
    }

    private static ImmutableArray<SubtitleReplacementLoss> FindSubtitleLosses(ProjectDocument source, ProjectLayer[] layers,
        SubtitleLine[] replacements, ProjectDocument result, CancellationToken cancellationToken)
    {
        var firstId = replacements[0].Id;
        var inherited = result.Subtitles.First(line => line.Id == firstId);
        var inheritedLayer = result.Layers.First(layer => layer.SubtitleId == firstId);
        var defaultLayer = new ProjectLayer();
        var originals = source.Subtitles.ToDictionary(line => line.Id);
        var ordered = replacements.OrderBy(line => line.Start).ToArray();
        var next = 0;
        var losses = ImmutableArray.CreateBuilder<SubtitleReplacementLoss>();
        foreach (var layer in layers.OrderBy(clip => clip.Start))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = originals[layer.SubtitleId!.Value];
            var fields = ImmutableArray.CreateBuilder<string>();
            if (!line.Karaoke.IsEmpty)
            {
                fields.Add("karaoke");
            }
            if (!line.InactiveKaraoke.IsEmpty)
            {
                fields.Add("inactiveKaraoke");
            }
            if (line.KaraokeStyle is not null || !line.KaraokeStyleSpans.IsEmpty)
            {
                fields.Add("karaokeStyle");
            }
            if (!line.InlineSpans.IsEmpty)
            {
                fields.Add("inlineSpans");
            }
            if (line.Style != inherited.Style || line.StyleName != inherited.StyleName || line.StylePresetId != inherited.StylePresetId)
            {
                fields.Add("style");
            }
            if (line.SpeakerId.HasValue)
            {
                fields.Add("speakerId");
            }
            if (!line.AnimationRanges.IsEmpty)
            {
                fields.Add("animationRanges");
            }
            if (!layer.Effects.IsEmpty)
            {
                fields.Add("effects");
            }
            if (!layer.Tracks.IsEmpty)
            {
                fields.Add("keyframes");
            }
            if (layer.Name != inheritedLayer.Name && layer.Name != defaultLayer.Name)
            {
                fields.Add("clipName");
            }
            if (layer.Fill != inheritedLayer.Fill || layer.Stroke != inheritedLayer.Stroke || layer.StrokeWidth != inheritedLayer.StrokeWidth)
            {
                fields.Add("clipPaint");
            }
            if (layer.Transform != inheritedLayer.Transform || layer.Opacity != inheritedLayer.Opacity ||
                layer.Blend != inheritedLayer.Blend || layer.Blur != inheritedLayer.Blur)
            {
                fields.Add("clipAppearance");
            }
            if (layer.Mask is not null)
            {
                fields.Add("mask");
            }
            if (layer.MotionPath is not null)
            {
                fields.Add("motionPath");
            }
            if (line.ColorTagId.HasValue)
            {
                while (next < ordered.Length && ordered[next].End <= line.Start)
                {
                    next++;
                }
                if (!AllOverlappingCuesTagged(ordered, next, line))
                {
                    fields.Add("colorTagId");
                }
            }
            if (fields.Count != 0)
            {
                losses.Add(new(line.Id, fields.ToImmutable()));
            }
        }
        return losses.ToImmutable();
    }

    private static bool AllOverlappingCuesTagged(SubtitleLine[] ordered, int first, SubtitleLine original)
    {
        var index = first;
        while (index < ordered.Length && ordered[index].Start < original.End)
        {
            if (!ordered[index].ColorTagId.HasValue)
            {
                return false;
            }
            index++;
        }
        return index > first;
    }
}
