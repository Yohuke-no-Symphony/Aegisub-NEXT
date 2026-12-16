using System.Collections.Immutable;
using AegiNext.Application.Speakers;

namespace AegiNext.Application.Presets;

public sealed partial class EffectLibraryRepository
{
    /// <summary>Commits a trained version only if its selected recordings are still present.</summary>
    public Task AddVoiceModelAsync(SpeakerVoiceModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        return UpdateVoiceModelsAsync(model.SpeakerId, voice =>
        {
            var available = voice.Samples.Select(sample => sample.Sha256).ToHashSet(StringComparer.Ordinal);
            if (voice.Models.Any(item => item.Id == model.Id) ||
                !model.Content.SampleHashes.All(available.Contains))
            {
                throw new InvalidOperationException("The training selection or version has changed. Refresh and retry.");
            }
            var version = Math.Max(checked(voice.LastModelVersion + 1), model.Version);
            var shared = voice.Models.FirstOrDefault(item => item.Sha256 == model.Sha256) ?? model;
            var stored = shared.WithReference(model.SpeakerId, new(model.Id, version, model.Sha256, model.CreatedAtUtc));
            return voice with { Models = voice.Models.Add(stored), LastModelVersion = version };
        }, cancellationToken);
    }

    /// <summary>Activates one version of a character, or returns to live sample matching when cleared.</summary>
    public Task ApplyVoiceModelAsync(Guid speakerId, Guid? modelId, CancellationToken cancellationToken = default) =>
        UpdateVoiceModelsAsync(speakerId, voice =>
        {
            if (modelId.HasValue && !voice.Models.Any(model => model.Id == modelId && model.Compatibility.IsSupported))
            {
                throw new InvalidOperationException("The selected voice model is missing or incompatible.");
            }
            return voice with { ActiveModelId = modelId };
        }, cancellationToken);

    /// <summary>Deletes a single version and clears its activation without changing the last issued number.</summary>
    public Task RemoveVoiceModelAsync(Guid speakerId, Guid modelId, CancellationToken cancellationToken = default) =>
        UpdateVoiceModelsAsync(speakerId, voice => voice with
        {
            Models = voice.Models.RemoveAll(model => model.Id == modelId),
            ActiveModelId = voice.ActiveModelId == modelId ? null : voice.ActiveModelId
        }, cancellationToken);

    private Task UpdateVoiceModelsAsync(Guid speakerId, Func<SpeakerVoiceProfile, SpeakerVoiceProfile> change,
        CancellationToken cancellationToken) =>
        UpdateContentAsync(snapshot =>
        {
            var existing = snapshot.Voices.FirstOrDefault(voice => voice.Speaker.Id == speakerId)
                ?? throw new InvalidOperationException("The voice model's character no longer exists.");
            return snapshot with { Voices = snapshot.Voices.Replace(existing, change(existing)) };
        }, cancellationToken: cancellationToken);

    private async Task<ImmutableArray<SpeakerVoiceModel>> ReadModelsAsync(SpeakerVoiceProfileReference voice,
        Dictionary<string, SpeakerVoiceModel> loaded, CancellationToken token)
    {
        if (voice.Models.IsDefaultOrEmpty)
        {
            return [];
        }
        var root = Path.Combine(DirectoryPath, SpeakerVoiceModelStore.DIRECTORY);
        RejectSymbolicLink(root);
        var models = ImmutableArray.CreateBuilder<SpeakerVoiceModel>(voice.Models.Length);
        foreach (var reference in voice.Models)
        {
            token.ThrowIfCancellationRequested();
            if (!loaded.TryGetValue(reference.Sha256, out var model))
            {
                var path = Path.Combine(root, SpeakerVoiceModelStore.FileName(reference.Sha256));
                RejectSymbolicLink(path);
                try
                {
                    var bytes = await PresetFileReader.ReadAsync(path, EffectLibraryPackageStore.MAXIMUM_FILE_BYTES, token).ConfigureAwait(false);
                    model = SpeakerVoiceModelStore.Deserialize(voice.Id, reference, bytes, token);
                }
                catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                {
                    throw new InvalidDataException("A voice model referenced by the library is missing.", error);
                }
                loaded.Add(reference.Sha256, model);
            }
            models.Add(model.WithReference(voice.Id, reference));
        }
        return models.MoveToImmutable();
    }

    private void AddModelEntries(ImmutableArray<SpeakerVoiceProfile> voices, Dictionary<string, ReadOnlyMemory<byte>> entries)
    {
        var root = Path.Combine(DirectoryPath, SpeakerVoiceModelStore.DIRECTORY);
        if (Directory.Exists(root))
        {
            RejectSymbolicLink(root);
        }
        var previous = Snapshot.Voices.SelectMany(voice => voice.Models).Select(model => model.Sha256).ToHashSet(StringComparer.Ordinal);
        foreach (var model in voices.SelectMany(voice => voice.Models).DistinctBy(model => model.Sha256))
        {
            var name = SpeakerVoiceModelStore.FileName(model.Sha256);
            var path = Path.Combine(root, name);
            if (previous.Contains(model.Sha256) && File.Exists(path))
            {
                RejectSymbolicLink(path);
                continue;
            }
            entries.Add(Path.Combine(SpeakerVoiceModelStore.DIRECTORY, name), model.Bytes.AsMemory());
        }
    }
}
