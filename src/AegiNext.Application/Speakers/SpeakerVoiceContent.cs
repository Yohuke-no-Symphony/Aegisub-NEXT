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

    internal static ImmutableArray<SpeakerVoiceProfileReference> References(ImmutableArray<SpeakerVoiceProfile> voices) =>
        voices.Select(voice => new SpeakerVoiceProfileReference(voice.Speaker.Id, voice.Speaker.Name, voice.Speaker.Color,
            voice.Samples.Select(sample => new SpeakerVoiceClipReference(sample.Sha256, sample.AddedAtUtc, sample.Origin)).ToImmutableArray())).ToImmutableArray();

    internal static bool HasOrigins(ImmutableArray<SpeakerVoiceProfile> voices) =>
        voices.Any(voice => voice.Samples.Any(sample => sample.Origin is not null));

    internal static bool SameReferences(ImmutableArray<SpeakerVoiceProfileReference> left, ImmutableArray<SpeakerVoiceProfileReference> right)
    {
        return left.IsDefault == right.IsDefault && (left.IsDefault || left.Length == right.Length &&
            left.Zip(right).All(pair => pair.First.Id == pair.Second.Id && pair.First.Name == pair.Second.Name &&
                pair.First.Color == pair.Second.Color && pair.First.Samples.SequenceEqual(pair.Second.Samples)));
    }

    internal static void ValidateReferences(ImmutableArray<SpeakerVoiceProfileReference> voices, bool expectOrigins)
    {
        var identities = new HashSet<Guid>();
        var hasOrigins = false;
        foreach (var voice in voices)
        {
            ValidateRole(voice?.Speaker, voice is null || voice.Samples.IsDefault, identities);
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
        if (hasOrigins != expectOrigins)
        {
            throw new InvalidDataException("The voice sample origins do not match the manifest version.");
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
            throw new InvalidDataException("The sound library WAV contains more content than 1 GiB.");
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
