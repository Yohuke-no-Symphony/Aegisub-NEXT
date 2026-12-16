using System.Collections.Immutable;
using AegiNext.Application.Speakers;

namespace AegiNext.Application.Presets;

internal sealed class EffectLibraryVoiceImport
{
    private readonly Dictionary<string, SpeakerVoiceClip> audio = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpeakerVoiceModel> models = new(StringComparer.Ordinal);
    private readonly Dictionary<(Guid Speaker, Guid Model), string> identities;

    internal EffectLibraryVoiceImport(ImmutableArray<SpeakerVoiceProfile> voices)
    {
        identities = voices.SelectMany(voice => voice.Models).ToDictionary(model => (model.SpeakerId, model.Id), model => model.Sha256);
    }

    internal List<EffectLibraryImportEntry> Capture(SpeakerVoiceProfile voice, string sourceName, ref long inputBytes)
    {
        var samples = ImmutableArray.CreateBuilder<SpeakerVoiceClip>(voice.Samples.Length);
        foreach (var sample in voice.Samples)
        {
            if (audio.TryGetValue(sample.Sha256, out var shared))
            {
                samples.Add(shared.WithMetadata(sample.AddedAtUtc, sample.Origin));
                continue;
            }
            inputBytes += sample.WavData.Length;
            SpeakerVoiceContent.RequireBudget(inputBytes);
            audio.Add(sample.Sha256, sample);
            samples.Add(sample);
        }
        var entries = new List<EffectLibraryImportEntry>();
        var versions = ImmutableArray.CreateBuilder<SpeakerVoiceModel>();
        var entry = new EffectLibraryImportEntry
        {
            Kind = EffectLibraryItemKind.VOICE,
            ExternalId = voice.Speaker.Id,
            SourceName = sourceName
        };
        foreach (var source in voice.Models)
        {
            if (!models.TryGetValue(source.Sha256, out var shared))
            {
                inputBytes += source.SizeBytes;
                SpeakerVoiceContent.RequireBudget(inputBytes);
                shared = source;
                models.Add(source.Sha256, shared);
            }
            var reference = new SpeakerVoiceModelReference(source.Id, source.Version, source.Sha256, source.CreatedAtUtc, true);
            var model = shared.WithReference(voice.Speaker.Id, reference);
            var key = (model.SpeakerId, model.Id);
            if (!identities.TryAdd(key, model.Sha256) && identities[key] != model.Sha256)
            {
                entries.Add(entry with
                {
                    Voice = voice with { Samples = [], Models = [model] },
                    HasVoiceModelConflict = true
                });
            }
            else
            {
                versions.Add(model);
            }
        }
        if (entries.Count == 0 || samples.Count > 0 || versions.Count > 0)
        {
            entries.Insert(0, entry with { Voice = voice with { Samples = samples.MoveToImmutable(), Models = versions.ToImmutable() } });
        }
        return entries;
    }

    internal static EffectLibraryImportRow AnalyzePartial(EffectLibraryImportRow row, SpeakerVoiceProfile incoming,
        SpeakerVoiceProfile? target, bool hasModelConflict)
    {
        if (hasModelConflict)
        {
            return row with
            {
                TargetId = incoming.Speaker.Id,
                IsVoiceMerge = true,
                Status = EffectLibraryImportStatus.CONFLICT,
                ConflictReason = EffectLibraryImportConflictReason.VOICE_MODEL_ID,
                ConflictingModelVersion = incoming.Models[0].Version,
                CanImportAsNewVersion = true,
                ConflictingNames = [target?.Speaker.Name ?? incoming.Speaker.Name]
            };
        }
        if (target is null)
        {
            return row with { Status = EffectLibraryImportStatus.NEW, CanImport = true };
        }
        var samples = target.Samples.Select(sample => sample.Sha256).ToHashSet(StringComparer.Ordinal);
        var models = target.Models.Select(model => (model.Id, model.Sha256)).ToHashSet();
        var hasNewContent = incoming.Samples.Any(sample => !samples.Contains(sample.Sha256)) ||
            incoming.Models.Any(model => !models.Contains((model.Id, model.Sha256)));
        var differentProfile = incoming.Speaker != target.Speaker;
        return row with
        {
            TargetId = target.Speaker.Id,
            IsVoiceMerge = true,
            CanImport = hasNewContent,
            CanMergeProfile = differentProfile,
            Status = hasNewContent ? EffectLibraryImportStatus.NEW :
                differentProfile ? EffectLibraryImportStatus.CONFLICT : EffectLibraryImportStatus.IDENTICAL,
            ConflictReason = differentProfile && !hasNewContent ? EffectLibraryImportConflictReason.DIFFERENT_CONTENT : EffectLibraryImportConflictReason.NONE,
            ConflictingNames = [target.Speaker.Name]
        };
    }

    internal static ImmutableArray<SpeakerVoiceProfile> Merge(ImmutableArray<SpeakerVoiceProfile> current,
        EffectLibraryImportPlan plan, EffectLibraryImportDecision[] choices)
    {
        var groups = plan.Rows.Where(row => row.Kind == EffectLibraryItemKind.VOICE && choices[row.Index] != EffectLibraryImportDecision.SKIP)
            .GroupBy(row => plan.Entries[row.Index].Voice!.Speaker.Id);
        var voices = current.ToBuilder();
        var positions = current.Select((voice, index) => (voice.Speaker.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index);
        foreach (var group in groups)
        {
            var known = positions.TryGetValue(group.Key, out var index);
            var inputs = group.Select(row => (Voice: plan.Entries[row.Index].Voice!, Decision: choices[row.Index]))
                .OrderBy(item => item.Voice.IsPartial).ToArray();
            var target = known ? voices[index] : new SpeakerVoiceProfile(inputs[0].Voice.Speaker, []);
            var merged = MergeRole(target, inputs);
            if (known)
            {
                voices[index] = merged;
            }
            else
            {
                voices.Add(merged);
            }
        }
        return voices.ToImmutable();
    }

    private static SpeakerVoiceProfile MergeRole(SpeakerVoiceProfile target,
        (SpeakerVoiceProfile Voice, EffectLibraryImportDecision Decision)[] inputs)
    {
        var speaker = target.Speaker;
        var samples = target.Samples.ToBuilder();
        var hashes = samples.Select(sample => sample.Sha256).ToHashSet(StringComparer.Ordinal);
        var models = target.Models.ToBuilder();
        var identities = models.ToDictionary(model => model.Id, model => model.Sha256);
        var content = models.DistinctBy(model => model.Sha256).ToDictionary(model => model.Sha256, StringComparer.Ordinal);
        var imported = new HashSet<(Guid Id, string Hash)>();
        var reserved = inputs.SelectMany(item => item.Voice.Models).Where(model => !identities.ContainsKey(model.Id))
            .Select(model => model.Version).ToHashSet();
        var last = target.LastModelVersion;
        foreach (var (voice, decision) in inputs)
        {
            if (!voice.IsPartial)
            {
                speaker = voice.Speaker;
                samples.Clear();
                hashes.Clear();
            }
            if (decision == EffectLibraryImportDecision.MERGE_PROFILE)
            {
                speaker = voice.Speaker;
            }
            foreach (var sample in voice.Samples)
            {
                if (hashes.Add(sample.Sha256))
                {
                    samples.Add(sample);
                }
            }
            foreach (var model in voice.Models)
            {
                if (!imported.Add((model.Id, model.Sha256)))
                {
                    continue;
                }
                var id = model.Id;
                if (decision == EffectLibraryImportDecision.AS_NEW_VERSION)
                {
                    id = Guid.NewGuid();
                }
                if (!identities.TryAdd(id, model.Sha256))
                {
                    if (identities[id] != model.Sha256)
                    {
                        throw new InvalidDataException("A voice model UUID conflicts with a different version.");
                    }
                    continue;
                }
                var version = model.Version;
                if (version <= target.LastModelVersion || !reserved.Remove(version))
                {
                    do
                    {
                        version = checked(++last);
                    }
                    while (reserved.Contains(version));
                }
                last = Math.Max(last, version);
                content.TryAdd(model.Sha256, model);
                models.Add(content[model.Sha256].WithReference(model.SpeakerId, new(id, version, model.Sha256, model.CreatedAtUtc, true)));
            }
        }
        return target with
        {
            Speaker = speaker,
            Samples = samples.ToImmutable(),
            Models = models.ToImmutable(),
            LastModelVersion = last
        };
    }
}
