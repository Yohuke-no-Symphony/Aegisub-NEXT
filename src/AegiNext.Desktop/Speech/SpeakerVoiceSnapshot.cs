using AegiNext.Application.Speakers;
using AegiNext.Desktop.Settings.Speakers;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerVoiceSnapshot(SpeakerEmbeddingCache Cache, SpeakerEmbeddingCacheBatch Batch,
    IReadOnlyList<SpeakerVoiceReference> References, IReadOnlyList<SpeakerVoiceTemplate> Templates,
    IReadOnlyList<SpeakerIncompatibleModel> IncompatibleModels)
{
    internal static async Task<SpeakerVoiceSnapshot> PrepareAsync(IEnumerable<SpeakerVoiceProfile> voices,
        SpeakerModelPackage package, bool includeAudio, SpeakerEmbeddingCache cache, string directory, CancellationToken token,
        IReadOnlySet<Guid>? targets = null)
    {
        var templates = new List<SpeakerVoiceTemplate>();
        var incompatible = new List<SpeakerIncompatibleModel>();
        var samples = new List<(Guid Id, string Name, SpeakerVoiceClip Clip, bool Embedded, bool NeedsAudio)>();
        foreach (var voice in voices)
        {
            token.ThrowIfCancellationRequested();
            var speaker = voice.Speaker;
            var needsAudio = includeAudio && (targets is null || targets.Contains(speaker.Id));
            HashSet<string>? trained = null;
            if (voice.ActiveModel is { } model)
            {
                if (!SpeakerModelCatalog.IsCompatible(model, package))
                {
                    incompatible.Add(new(speaker.Id, speaker.Name, model.Id, model.Compatibility.ModelId));
                    continue;
                }

                var content = model.Content;
                templates.Add(new(speaker.Id, speaker.Name, model.Id, content.Centroid.ToArray(),
                    content.Embeddings.Select(vector => vector.ToArray()).ToArray(), content.SampleHashes.ToArray(),
                    voice.Samples.Select(clip => clip.Sha256).ToArray(), content.PeerScores.ToArray()));
                if (!needsAudio)
                {
                    continue;
                }
                trained = content.SampleHashes.ToHashSet(StringComparer.Ordinal);
            }
            foreach (var clip in voice.Samples)
            {
                if (trained is null || clip.Duration >= SpeakerVoxLock.MinimumReferenceDuration)
                {
                    samples.Add((speaker.Id, speaker.Name, clip, trained?.Contains(clip.Sha256) == true,
                        needsAudio && clip.Duration >= SpeakerVoxLock.MinimumReferenceDuration));
                }
            }
        }

        var hashes = samples.Where(item => !item.Embedded).Select(item => item.Clip.Sha256).Distinct(StringComparer.Ordinal);
        var batch = await cache.ReadAsync(package.Id, package.Files[0].Sha256, hashes, token).ConfigureAwait(false);
        var references = new List<SpeakerVoiceReference>();
        var staged = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, name, clip, _, needsAudio) in samples)
        {
            token.ThrowIfCancellationRequested();
            var path = string.Empty;
            if (needsAudio || !batch.Hits.ContainsKey(clip.Sha256))
            {
                path = Path.Combine(directory, clip.Sha256 + ".wav");
                if (staged.Add(clip.Sha256))
                {
                    if (staged.Count == 1)
                    {
                        if (OperatingSystem.IsWindows())
                        {
                            Directory.CreateDirectory(directory);
                        }
                        else
                        {
                            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                        }
                    }
                    await File.WriteAllBytesAsync(path, clip.WavData.AsMemory(), token).ConfigureAwait(false);
                }
            }
            references.Add(new(id, name, path, clip.Sha256, needsAudio));
        }
        return new(cache, batch, references, templates, incompatible);
    }
}
