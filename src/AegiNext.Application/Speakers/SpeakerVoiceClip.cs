using System.Collections.Immutable;
using System.Security.Cryptography;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

/// <summary>Immutable voice samples with added timestamps, playback durations, and content identifiers.</summary>
public sealed class SpeakerVoiceClip
{
    /// <summary>Create voice samples using standardized mono PCM WAV.</summary>
    public SpeakerVoiceClip(ImmutableArray<byte> wavData, DateTimeOffset addedAtUtc)
        : this(wavData, addedAtUtc, SpeakerVoicePcm.Duration(wavData.AsSpan()), Convert.ToHexStringLower(SHA256.HashData(wavData.AsSpan())))
    {
    }

    private SpeakerVoiceClip(ImmutableArray<byte> wavData, DateTimeOffset addedAtUtc, MediaTime duration, string sha256)
    {
        WavData = wavData;
        AddedAtUtc = addedAtUtc.ToUniversalTime();
        Duration = duration;
        Sha256 = sha256;
    }

    public ImmutableArray<byte> WavData { get; }
    public DateTimeOffset AddedAtUtc { get; }
    public MediaTime Duration { get; }
    public string Sha256 { get; }

    internal SpeakerVoiceClip WithAddedAt(DateTimeOffset addedAtUtc) =>
        addedAtUtc == AddedAtUtc ? this : new(WavData, addedAtUtc, Duration, Sha256);
}
