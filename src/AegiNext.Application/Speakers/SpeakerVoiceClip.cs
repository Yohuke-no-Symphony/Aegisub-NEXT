using System.Collections.Immutable;
using System.Security.Cryptography;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

/// <summary>Immutable voice samples with added timestamps, playback durations, and content identifiers.</summary>
public sealed class SpeakerVoiceClip
{
    /// <summary>Create voice samples using standardized mono PCM WAV.</summary>
    public SpeakerVoiceClip(ImmutableArray<byte> wavData, DateTimeOffset addedAtUtc, SpeakerVoiceOrigin? origin = null)
        : this(wavData, addedAtUtc, origin, SpeakerVoicePcm.Duration(wavData.AsSpan()), Convert.ToHexStringLower(SHA256.HashData(wavData.AsSpan())))
    {
        origin?.Validate();
    }

    private SpeakerVoiceClip(ImmutableArray<byte> wavData, DateTimeOffset addedAtUtc, SpeakerVoiceOrigin? origin, MediaTime duration, string sha256)
    {
        WavData = wavData;
        AddedAtUtc = addedAtUtc.ToUniversalTime();
        Origin = origin;
        Duration = duration;
        Sha256 = sha256;
    }

    public ImmutableArray<byte> WavData { get; }
    public DateTimeOffset AddedAtUtc { get; }
    public SpeakerVoiceOrigin? Origin { get; }
    public MediaTime Duration { get; }
    public string Sha256 { get; }

    internal SpeakerVoiceClip WithMetadata(DateTimeOffset addedAtUtc, SpeakerVoiceOrigin? origin) =>
        addedAtUtc == AddedAtUtc && origin == Origin ? this : new(WavData, addedAtUtc, origin, Duration, Sha256);
}
