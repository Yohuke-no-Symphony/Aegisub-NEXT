using System.Collections.Immutable;
using AegiNext.Application.Presets;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

internal static class SpeakerVoiceContent
{
    internal const string AUDIO_DIRECTORY = "voices";
    internal const string WAV_EXTENSION = ".wav";

    internal static string FileName(string sha256)
    {
        if (sha256 is null || sha256.Length != 64 || sha256.AsSpan().ContainsAnyExcept("0123456789abcdef"))
        {
            throw new InvalidDataException("The voice sample summary is not in the standard format of SHA-256.");
        }
        return sha256 + WAV_EXTENSION;
    }

    internal static ImmutableArray<SpeakerVoiceProfileReference> References(ImmutableArray<SpeakerVoiceProfile> voices,
        bool extended = false, bool exchange = false)
    {
        var result = ImmutableArray.CreateBuilder<SpeakerVoiceProfileReference>(voices.Length);
        foreach (var voice in voices)
        {
            if (voice.Models.IsDefault || voice.Models.Any(model => model is null || model.SpeakerId != voice.Speaker.Id))
            {
                throw new InvalidDataException("A voice model does not belong to its character.");
            }
            result.Add(new(voice.Speaker.Id, voice.Speaker.Name, voice.Speaker.Color,
                [.. voice.Samples.Select(sample => new SpeakerVoiceClipReference(sample.Sha256, sample.AddedAtUtc, sample.Origin))])
            {
                Models = extended ? [.. voice.Models.Select(model => new SpeakerVoiceModelReference(
                    model.Id, model.Version, model.Sha256, model.CreatedAtUtc, !exchange && model.IsImported))] : default,
                ActiveModelId = exchange ? null : voice.ActiveModelId,
                LastModelVersion = exchange ? 0 : voice.LastModelVersion,
                Scope = extended && exchange ? Scope(voice.Samples.Length, voice.Models.Length) : null
            });
        }
        return result.MoveToImmutable();
    }

    private static string Scope(int samples, int models) => (samples > 0, models > 0) switch
    {
        (true, true) => "samples+models",
        (true, false) => "samples",
        (false, true) => "models",
        _ => "profile"
    };

    internal static bool HasOrigins(ImmutableArray<SpeakerVoiceProfile> voices) =>
        voices.Any(voice => voice.Samples.Any(sample => sample.Origin is not null));

    internal static bool SameReferences(ImmutableArray<SpeakerVoiceProfileReference> left, ImmutableArray<SpeakerVoiceProfileReference> right)
    {
        return left.IsDefault == right.IsDefault && (left.IsDefault || left.Length == right.Length &&
            left.Zip(right).All(pair => pair.First.Id == pair.Second.Id && pair.First.Name == pair.Second.Name &&
                pair.First.Color == pair.Second.Color && pair.First.Samples.SequenceEqual(pair.Second.Samples) &&
                pair.First.ActiveModelId == pair.Second.ActiveModelId && pair.First.LastModelVersion == pair.Second.LastModelVersion &&
                pair.First.Models.IsDefault == pair.Second.Models.IsDefault &&
                (pair.First.Models.IsDefault || pair.First.Models.SequenceEqual(pair.Second.Models))));
    }

    internal static void ValidateReferences(ImmutableArray<SpeakerVoiceProfileReference> voices, bool expectOrigins,
        bool extended = false, bool exchange = false)
    {
        var identities = new HashSet<Guid>();
        var hasOrigins = false;
        foreach (var voice in voices)
        {
            ValidateRole(voice?.Speaker, voice is null || voice.Samples.IsDefault, identities);
            ValidateModels(voice!, extended, exchange);
            var samples = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sample in voice!.Samples)
            {
                if (sample is null || sample.AddedAtUtc.Offset != TimeSpan.Zero || !samples.Add(FileName(sample.Sha256)))
                {
                    throw new InvalidDataException("The role contains invalid or duplicate voice sample references.");
                }
                if (sample.Origin is { } origin)
                {
                    origin.Validate();
                    hasOrigins = true;
                }
            }
        }
        if (!extended && hasOrigins != expectOrigins)
        {
            throw new InvalidDataException("The voice sample origins do not match the manifest version.");
        }
    }

    private static void ValidateModels(SpeakerVoiceProfileReference voice, bool extended, bool exchange)
    {
        if (extended == voice.Models.IsDefault || (!extended || exchange) && (voice.LastModelVersion != 0 || voice.ActiveModelId.HasValue) ||
            voice.LastModelVersion < 0 || voice.Scope != (extended && exchange ? Scope(voice.Samples.Length, voice.Models.Length) : null))
        {
            throw new InvalidDataException("The voice model fields do not match the manifest format.");
        }
        if (!extended)
        {
            return;
        }
        var ids = new HashSet<Guid>();
        var versions = new HashSet<int>();
        foreach (var model in voice.Models)
        {
            if (model is null || !ids.Add(model.Id) || !versions.Add(model.Version) ||
                (!exchange && model.Version > voice.LastModelVersion) || (exchange && model.IsImported))
            {
                throw new InvalidDataException("A voice model identity or version number is invalid.");
            }
            model.Validate();
        }
        if (voice.ActiveModelId is { } active && !ids.Contains(active))
        {
            throw new InvalidDataException("The active voice model does not exist.");
        }
    }

    internal static Dictionary<string, SpeakerVoiceClip> CollectAudio(ImmutableArray<SpeakerVoiceProfile> voices)
    {
        if (voices.IsDefault)
        {
            throw new InvalidDataException("The sound library entry collection is invalid.");
        }
        var identities = new HashSet<Guid>();
        var files = new Dictionary<string, SpeakerVoiceClip>(StringComparer.Ordinal);
        long bytes = 0;
        foreach (var voice in voices)
        {
            ValidateRole(voice?.Speaker, voice is null || voice.Samples.IsDefault, identities);
            var samples = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sample in voice!.Samples)
            {
                if (sample is null || !samples.Add(sample.Sha256))
                {
                    throw new InvalidDataException("The role contains invalid or duplicate voice samples.");
                }
                if (files.TryAdd(sample.Sha256, sample))
                {
                    bytes += sample.WavData.Length;
                    RequireBudget(bytes);
                }
            }
        }
        return files;
    }

    internal static ImmutableArray<SpeakerVoiceProfile> ShareAudio(ImmutableArray<SpeakerVoiceProfile> voices,
        Dictionary<string, SpeakerVoiceClip> audio)
    {
        ImmutableArray<SpeakerVoiceProfile>.Builder? updated = null;
        for (var voiceIndex = 0; voiceIndex < voices.Length; voiceIndex++)
        {
            var voice = voices[voiceIndex];
            ImmutableArray<SpeakerVoiceClip>.Builder? samples = null;
            for (var sampleIndex = 0; sampleIndex < voice.Samples.Length; sampleIndex++)
            {
                var sample = voice.Samples[sampleIndex];
                var shared = audio[sample.Sha256];
                if (!sample.WavData.Equals(shared.WavData))
                {
                    samples ??= voice.Samples.ToBuilder();
                    samples[sampleIndex] = shared.WithMetadata(sample.AddedAtUtc, sample.Origin);
                }
            }
            if (samples is not null)
            {
                updated ??= voices.ToBuilder();
                updated[voiceIndex] = voice with { Samples = samples.ToImmutable() };
            }
        }
        return updated?.ToImmutable() ?? voices;
    }

    internal static void RequireBudget(long bytes)
    {
        if (bytes > EffectLibraryPackageStore.MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("Voice library content exceeds 1 GiB.");
        }
    }

    private static void ValidateRole(ProjectSpeaker? speaker, bool missingSamples, HashSet<Guid> identities)
    {
        if (speaker is null || missingSamples || !identities.Add(speaker.Id))
        {
            throw new InvalidDataException("The voice sample database's character information is invalid, or the voice samples are duplicated or not declared.");
        }
        speaker.Validate();
    }
}
