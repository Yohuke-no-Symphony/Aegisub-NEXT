using System.Collections.Immutable;
using System.Numerics;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

/// <summary>Immutable snapshot editing service; one Apply corresponds to one reversible transaction. If the validation fails, it will not be recorded in history.</summary>
public sealed partial class ProjectEditor
{
    private readonly Lock gate = new();
    private readonly int historyLimit;
    private readonly List<ProjectHistoryEntry> undo = [];
    private readonly List<ProjectHistoryEntry> redo = [];
    private ProjectDocument snapshot;
    private ProjectDocument saved;
    private bool editing;

    /// <summary>Created a verified project editing session; the history is bounded by the number of transactions.</summary>
    public ProjectEditor(ProjectDocument? document = null, int historyLimit = 100)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(historyLimit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(historyLimit, 10000);
        snapshot = document ?? new();
        ProjectValidator.Validate(snapshot);
        saved = snapshot;
        this.historyLimit = historyLimit;
    }

    public event EventHandler? Changed;
    public event EventHandler<ProjectEditorChangedEventArgs>? StateChanged;

    public ProjectDocument Snapshot
    {
        get
        {
            lock (gate)
            {
                return snapshot;
            }
        }
    }
    public bool CanUndo
    {
        get
        {
            lock (gate)
            {
                return undo.Count > 0;
            }
        }
    }
    public bool CanRedo
    {
        get
        {
            lock (gate)
            {
                return redo.Count > 0;
            }
        }
    }
    public bool HasUnsavedChanges
    {
        get
        {
            lock (gate)
            {
                return !ReferenceEquals(snapshot, saved);
            }
        }
    }
    public string? UndoLabel
    {
        get
        {
            lock (gate)
            {
                return undo.Count == 0 ? null : undo[^1].Label;
            }
        }
    }
    public string? RedoLabel
    {
        get
        {
            lock (gate)
            {
                return redo.Count == 0 ? null : redo[^1].Label;
            }
        }
    }

    /// <summary>Commit the entire snapshot transaction; the same editing task cannot be re-entered in the session.</summary>
    public void Apply(string label, Func<ProjectDocument, ProjectDocument> edit)
    {
        Apply(label, edit, validateAllEffects: false);
    }

    private void Apply(string label, Func<ProjectDocument, ProjectDocument> edit, bool validateAllEffects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(edit);
        lock (gate)
        {
            EnsureNotEditing();
            editing = true;
            try
            {
                var next = edit(snapshot) ?? throw new InvalidOperationException("Editors cannot return empty items.");
                ValidateMaskTopologyEdits(snapshot, next);
                ProjectValidator.Validate(next);
                if (next == snapshot)
                {
                    return;
                }
                ProjectEditingOperations.ValidateEffectInstanceCompilation(next, validateAllEffects ? null : snapshot);

                undo.Add(new(label, snapshot, next));
                if (undo.Count > historyLimit)
                {
                    undo.RemoveAt(0);
                }

                redo.Clear();
                snapshot = next;
            }
            finally
            {
                editing = false;
            }
        }

        NotifyChanged(ProjectEditorChangeKind.DOCUMENT);
    }

    /// <summary>Revokes the most recent transaction. Returns false if there is no history available.</summary>
    public bool Undo()
    {
        lock (gate)
        {
            EnsureNotEditing();
            if (undo.Count == 0)
            {
                return false;
            }

            var entry = undo[^1];
            undo.RemoveAt(undo.Count - 1);
            redo.Add(entry);
            snapshot = entry.Before;
        }

        NotifyChanged(ProjectEditorChangeKind.DOCUMENT);
        return true;
    }

    /// <summary>Redo the recently undone transactions. Note that the branch editing mode will clear any history related to redoing operations.</summary>
    public bool Redo()
    {
        lock (gate)
        {
            EnsureNotEditing();
            if (redo.Count == 0)
            {
                return false;
            }

            var entry = redo[^1];
            redo.RemoveAt(redo.Count - 1);
            undo.Add(entry);
            snapshot = entry.After;
        }

        NotifyChanged(ProjectEditorChangeKind.DOCUMENT);
        return true;
    }

    /// <summary>Load the new saved project and clear its history.</summary>
    public void Reset(ProjectDocument document)
    {
        ProjectValidator.Validate(document);
        lock (gate)
        {
            EnsureNotEditing();
            snapshot = document;
            saved = document;
            undo.Clear();
            redo.Clear();
        }

        NotifyChanged(ProjectEditorChangeKind.DOCUMENT);
    }

    /// <summary>Mark the snapshot that actually writes to the disk; saving old snapshots in the background will prevent newer edits from being mistakenly marked as saved.</summary>
    public void MarkSaved(ProjectDocument? savedSnapshot = null)
    {
        lock (gate)
        {
            EnsureNotEditing();
            saved = savedSnapshot ?? snapshot;
        }

        NotifyChanged(ProjectEditorChangeKind.SAVE_POINT);
    }

    /// <summary>Add subtitle lines and subtitle layers to the existing tracks as a transaction. Creation is rejected when there are no tracks available.</summary>
    public Guid AddSubtitle(MediaTime start, MediaTime end, string text, Guid? trackId = null, SubtitleStyle? fallbackStyle = null)
    {
        var targetTrackId = trackId ?? Snapshot.Tracks.FirstOrDefault()?.Id
            ?? throw new InvalidOperationException("Please create a new track first.");
        var line = new SubtitleLine { Start = start, End = end, Text = text };
        AddSubtitles([line], targetTrackId, fallbackStyle);
        return line.Id;
    }

    /// <summary>Import the subtitle lines individually and create corresponding composite layers.</summary>
    public void AddSubtitles(IEnumerable<SubtitleLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var imported = lines.ToImmutableArray();
        Apply("Import subtitles", document =>
        {
            if (imported.IsEmpty)
            {
                return document;
            }
            var trackId = document.Tracks.FirstOrDefault()?.Id
                ?? throw new InvalidOperationException("Please create a new track first.");
            return document with
            {
                Subtitles = document.Subtitles.AddRange(imported),
                Layers = document.Layers.AddRange(imported.Select(line => CreateSubtitleLayer(line) with { TrackId = trackId }))
            };
        });
    }

    /// <summary>Import the entire batch of subtitles into the specified tracks; any collisions or illegal items will result in the entire import being rejected.</summary>
    public void AddSubtitles(IEnumerable<SubtitleLine> lines, Guid trackId, SubtitleStyle? fallbackStyle = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var imported = lines.ToImmutableArray();
        Apply("Import subtitles", document => ProjectEditingOperations.CreateSubtitleClips(document, imported, trackId, fallbackStyle));
    }

    /// <summary>Update the subtitle content or style; directly modify the time to synchronize with the corresponding layer based on the trim semantics.</summary>
    public void UpdateSubtitle(Guid id, Func<SubtitleLine, SubtitleLine> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        Apply("Edit subtitle", document =>
        {
            var index = FindSubtitle(document, id);
            var before = document.Subtitles[index];
            var after = edit(before) ?? throw new InvalidOperationException("The subtitle cannot be empty.");
            if (after.Id != id)
            {
                throw new InvalidOperationException("Editors cannot change the subtitle labels.");
            }

            after = SubtitleAnimationRangeEditing.RemapTextChange(before, after);

            if (after == before)
            {
                return document;
            }

            return document with
            {
                Subtitles = document.Subtitles.SetItem(index, after),
                Layers = MapLayers(document.Layers, layer => layer.SubtitleId == id ? LayerAnimationTiming.Clip(ProjectEditingOperations.PruneEffectInstanceTargets(SubtitleAnimationRangeEditing.PruneTargets(layer, after), after) with
                {
                    Start = after.Start, End = after.End, AnimationOffset = layer.AnimationOffset + after.Start - before.Start
                }) : layer)
            };
        });
    }

    /// <summary>Remove the subtitle and its layers, without retaining any floating references.</summary>
    public void RemoveSubtitle(Guid id)
    {
        Apply("Remove subtitle", document => document with
        {
            Subtitles = document.Subtitles.RemoveAt(FindSubtitle(document, id)),
            Layers = RemoveLayers(document.Layers, layer => layer.SubtitleId == id)
        });
    }

    /// <summary>For the overall subtitle movement, keep the relative content timing of animations, paths, and karaoke.</summary>
    public void ShiftSubtitle(Guid id, MediaTime offset)
    {
        Apply("Move subtitle", document =>
        {
            var index = FindSubtitle(document, id);
            if (offset == MediaTime.Zero)
            {
                return document;
            }

            var line = document.Subtitles[index];
            return document with
            {
                Subtitles = document.Subtitles.SetItem(index, line with { Start = line.Start + offset, End = line.End + offset }),
                Layers = MapLayers(document.Layers, layer => layer.SubtitleId == id ? layer with
                {
                    Start = layer.Start + offset, End = layer.End + offset
                } : layer)
            };
        });
    }

    /// <summary>CROP Maintains content phase; STRETCH Precise rescheduling of key frames, paths, karaoke, and content offsets.</summary>
    public void SetSubtitleTiming(Guid id, MediaTime start, MediaTime end, TimelineEditMode mode)
    {
        if (start >= end || !Enum.IsDefined(mode))
        {
            throw new ArgumentException("The subtitle time or editing mode is invalid.", nameof(end));
        }

        Apply(mode == TimelineEditMode.CROP ? "Crop subtitle" : "Stretch subtitle", document =>
        {
            var index = FindSubtitle(document, id);
            var line = document.Subtitles[index];
            if (line.Start == start && line.End == end)
            {
                return document;
            }

            var oldDuration = line.End - line.Start;
            var newDuration = end - start;
            var karaoke = mode == TimelineEditMode.CROP ? line.Karaoke : ScaleKaraoke(line.Karaoke, newDuration, oldDuration);
            var inactiveKaraoke = mode == TimelineEditMode.CROP
                ? line.InactiveKaraoke : ScaleKaraoke(line.InactiveKaraoke, newDuration, oldDuration);
            return document with
            {
                Subtitles = document.Subtitles.SetItem(index, line with
                {
                    Start = start, End = end, Karaoke = karaoke, InactiveKaraoke = inactiveKaraoke
                }),
                Layers = MapLayers(document.Layers, layer => layer.SubtitleId != id ? layer : LayerAnimationTiming.Retime(layer, start, end, mode))
            };
        });
    }

    /// <summary>For the overall clip, retain the local duration of the animation; synchronize the subtitle layer with its corresponding subtitle lines.</summary>
    public void ShiftLayer(Guid id, MediaTime offset)
    {
        var layer = FindLayer(Snapshot.Layers, id);
        if (layer.SubtitleId is { } subtitleId)
        {
            ShiftSubtitle(subtitleId, offset);
            return;
        }

        UpdateLayer(id, value => value with { Start = value.Start + offset, End = value.End + offset });
    }

    /// <summary>Trim or stretch the layer range according to the semantics; the subtitle layer synchronizes its subtitle lines.</summary>
    public void SetLayerTiming(Guid id, MediaTime start, MediaTime end, TimelineEditMode mode)
    {
        if (start >= end || !Enum.IsDefined(mode))
        {
            throw new ArgumentException("The layer's time or editing mode is invalid.", nameof(end));
        }

        var layer = FindLayer(Snapshot.Layers, id);
        if (layer.SubtitleId is { } subtitleId)
        {
            SetSubtitleTiming(subtitleId, start, end, mode);
            return;
        }

        UpdateLayer(id, value => LayerAnimationTiming.Retime(value, start, end, mode));
    }

    /// <summary>Add clip with clear track attribution.</summary>
    public void AddLayer(ProjectLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        Apply("Add layer", document => document with { Layers = document.Layers.Add(layer) });
    }

    /// <summary>Update the clip to maintain a stable identifier.</summary>
    public void UpdateLayer(Guid id, Func<ProjectLayer, ProjectLayer> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        Apply("Edit layer", document =>
        {
            var found = false;
            var layers = MapLayers(document.Layers, layer =>
            {
                if (layer.Id != id)
                {
                    return layer;
                }

                found = true;
                var next = edit(layer);
                if (next is null || next.Id != id)
                {
                    throw new InvalidOperationException("The layer cannot be empty or have its status changed.");
                }

                if (next.Start != layer.Start || next.End != layer.End || next.AnimationOffset != layer.AnimationOffset)
                {
                    next = LayerAnimationTiming.Clip(next);
                }

                return next == layer ? layer : next;
            });
            if (!found)
            {
                throw new KeyNotFoundException("The layer does not exist.");
            }

            return layers == document.Layers ? document : document with { Layers = layers };
        });
    }

    /// <summary>Insert or replace keyframes with the same attribute and exact time.</summary>
    public void SetKeyframe(Guid layerId, AnimationProperty property, Keyframe keyframe)
    {
        SetKeyframe(layerId, new AnimationTrackTarget(property), keyframe);
    }

    /// <summary>Insert or replace keyframes that represent the same complete target and the same exact time. Implicit rewriting of ordered transforms is not allowed.</summary>
    public void SetKeyframe(Guid layerId, AnimationTrackTarget target, Keyframe keyframe)
    {
        ArgumentNullException.ThrowIfNull(keyframe);
        UpdateLayer(layerId, layer =>
        {
            if (LayerAnimationTiming.ClampTime(layer, keyframe.Time) != keyframe.Time)
            {
                throw new ArgumentOutOfRangeException(nameof(keyframe), "Keyframes must be located within the clip.");
            }

            var existing = layer.Tracks.FirstOrDefault(track => track.Target == target);
            if (existing?.IsOrdered == true)
            {
                throw new InvalidOperationException("Ordered transforms must be edited according to the operation identifier and cannot be implicitly replaced by keyframes.");
            }

            if (existing?.Keyframes.FirstOrDefault(frame => frame.Time == keyframe.Time) == keyframe)
            {
                return layer;
            }

            var frames = (existing?.Keyframes ?? []).Where(frame => frame.Time != keyframe.Time)
                .Append(keyframe).OrderBy(frame => frame.Time).ToImmutableArray();
            return layer with
            {
                Tracks = layer.Tracks.Where(track => track.Target != target).Append(new(target, frames)).ToImmutableArray()
            };
        });
    }

    /// <summary>Apply the preset to the specified layer while retaining the content and identifiers.</summary>
    public void ApplyPreset(Guid layerId, EffectPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        UpdateLayer(layerId, layer =>
        {
            var origin = LayerAnimationTiming.GetRange(layer).Minimum;
            var style = layer.SubtitleId is { } subtitleId ? snapshot.Subtitles[FindSubtitle(snapshot, subtitleId)].Style : null;
            var tracks = LegacyAnimationTrackMigration.Merge(preset.Tracks, AnimationProperty.FILL, style?.Fill ?? layer.Fill);
            tracks = LegacyAnimationTrackMigration.Merge(tracks, AnimationProperty.STROKE, style?.Stroke ?? layer.Stroke);
            if (tracks.Any(track => !track.IsOrdered && layer.Tracks.Any(existing => existing.Target == track.Target && existing.IsOrdered)))
            {
                throw new InvalidOperationException("Presets cannot implicitly replace existing ordered transforms with keyframes.");
            }

            return LayerAnimationTiming.Clip(layer with
            {
                Tracks = tracks.Select(track => track with
                {
                    Keyframes = track.Keyframes.Select(frame => frame with { Time = frame.Time + origin }).ToImmutableArray(),
                    Transforms = track.Transforms.Select(operation => operation with
                    {
                        Start = operation.Start + origin, End = operation.End + origin
                    }).ToImmutableArray()
                }).ToImmutableArray(), MotionPath = preset.MotionPath, Blend = preset.Blend
            });
        });
    }

    private void EnsureNotEditing()
    {
        if (editing)
        {
            throw new InvalidOperationException("The editor cannot re-enter the editing session.");
        }
    }

    private void NotifyChanged(ProjectEditorChangeKind kind)
    {
        StateChanged?.Invoke(this, new(kind));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static ProjectLayer CreateSubtitleLayer(SubtitleLine line)
    {
        return new() { Id = line.Id, Name = "Subtitle", Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End };
    }

    private static int FindSubtitle(ProjectDocument document, Guid id)
    {
        for (var index = 0; index < document.Subtitles.Length; index++)
        {
            if (document.Subtitles[index].Id == id)
            {
                return index;
            }
        }

        throw new KeyNotFoundException("There are no subtitles.");
    }

    private static ProjectLayer FindLayer(ImmutableArray<ProjectLayer> layers, Guid id)
    {
        foreach (var layer in layers)
        {
            if (layer.Id == id)
            {
                return layer;
            }
        }

        throw new KeyNotFoundException("The layer does not exist.");
    }

    private static ImmutableArray<ProjectLayer> MapLayers(ImmutableArray<ProjectLayer> layers, Func<ProjectLayer, ProjectLayer> map)
    {
        ImmutableArray<ProjectLayer>.Builder? changed = null;
        for (var index = 0; index < layers.Length; index++)
        {
            var layer = layers[index];
            var next = map(layer);
            if (next != layer)
            {
                changed ??= layers.ToBuilder();
                changed[index] = next;
            }
        }

        return changed?.ToImmutable() ?? layers;
    }

    private static ImmutableArray<ProjectLayer> RemoveLayers(ImmutableArray<ProjectLayer> layers, Func<ProjectLayer, bool> remove)
    {
        return layers.Where(layer => !remove(layer)).ToImmutableArray();
    }

    private static MediaTime Scale(MediaTime time, MediaTime newDuration, MediaTime oldDuration)
    {
        var numerator = (BigInteger)time.Numerator * newDuration.Numerator * oldDuration.Denominator;
        var denominator = (BigInteger)time.Denominator * newDuration.Denominator * oldDuration.Numerator;
        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
        return new(checked((long)(numerator / divisor)), checked((long)(denominator / divisor)));
    }

    private static ImmutableArray<KaraokeSegment> ScaleKaraoke(ImmutableArray<KaraokeSegment> segments,
        MediaTime newDuration, MediaTime oldDuration)
    {
        return segments.Select(segment => segment with
        {
            Start = Scale(segment.Start, newDuration, oldDuration), End = Scale(segment.End, newDuration, oldDuration)
        }).ToImmutableArray();
    }
}
