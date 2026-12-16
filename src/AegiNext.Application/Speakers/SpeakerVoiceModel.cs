using System.Collections.Immutable;
using System.Security.Cryptography;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

/// <summary>A portable role recognition model, independent of source WAV files and rebuildable caches.</summary>
public sealed record SpeakerVoiceModel
{
    internal SpeakerVoiceModel(Guid speakerId, SpeakerVoiceModelReference reference, SpeakerVoiceModelCompatibility compatibility,
        SpeakerVoiceModelContent content, MediaTime duration, string libraryFingerprint, ImmutableArray<byte> bytes)
    {
        if (speakerId == Guid.Empty || duration <= MediaTime.Zero || duration > new MediaTime((long)content.Embeddings.Length * SpeakerVoicePcm.MAXIMUM_SECONDS))
        {
            throw new InvalidDataException("Invalid voice model owner or duration.");
        }
        SpeakerId = speakerId;
        Id = reference.Id;
        Version = reference.Version;
        IsImported = reference.IsImported;
        Sha256 = reference.Sha256;
        Compatibility = compatibility;
        Content = content;
        Metadata = new(reference.CreatedAtUtc, content.SampleHashes.Length, duration, FingerprintHashes(content.SampleHashes),
            libraryFingerprint, content.PeerScores.Average());
        Bytes = bytes;
    }

    public Guid Id { get; internal init; }
    public Guid SpeakerId { get; }
    public int Version { get; internal init; }
    public string Sha256 { get; }
    public SpeakerVoiceModelMetadata Metadata { get; private init; }
    public SpeakerVoiceModelCompatibility Compatibility { get; }
    public SpeakerVoiceModelContent Content { get; }
    public bool IsImported { get; internal init; }
    public DateTimeOffset CreatedAtUtc => Metadata.CreatedAtUtc;
    public int SampleCount => Metadata.SampleCount;
    public MediaTime Duration => Metadata.Duration;
    public long SizeBytes => Bytes.Length;
    internal ImmutableArray<byte> Bytes { get; }

    internal SpeakerVoiceModel WithReference(Guid owner, SpeakerVoiceModelReference reference)
    {
        if (owner != SpeakerId || reference.Sha256 != Sha256)
        {
            throw new InvalidDataException("A voice model cannot be used by a different owner.");
        }
        if (reference.Id == Id && reference.Version == Version && reference.CreatedAtUtc == CreatedAtUtc && reference.IsImported == IsImported)
        {
            return this;
        }
        return this with
        {
            Id = reference.Id,
            Version = reference.Version,
            IsImported = reference.IsImported,
            Metadata = Metadata with { CreatedAtUtc = reference.CreatedAtUtc }
        };
    }

    /// <summary>Builds a new version from one normalized embedding per selected recording.</summary>
    public static SpeakerVoiceModel Create(Guid speakerId, int version, SpeakerVoiceModelCompatibility compatibility,
        IReadOnlyList<SpeakerVoiceClip> clips, IReadOnlyList<float[]> vectors, string? libraryFingerprint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(compatibility);
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(vectors);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        cancellationToken.ThrowIfCancellationRequested();
        compatibility.Validate();
        var content = SpeakerVoiceModelContent.Build([.. clips.Select(clip => clip.Sha256)],
            [.. vectors.Select(vector => ImmutableArray.CreateRange(vector))], compatibility.Dimension, cancellationToken);
        var duration = clips.Aggregate(MediaTime.Zero, (sum, clip) => sum + clip.Duration);
        libraryFingerprint ??= FingerprintHashes(content.SampleHashes);
        SpeakerVoiceModelStore.RequireDigest(libraryFingerprint);
        var bytes = SpeakerVoiceModelStore.Serialize(speakerId, compatibility, content, duration, libraryFingerprint, cancellationToken);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan()));
        var reference = new SpeakerVoiceModelReference(Guid.NewGuid(), version, hash, DateTimeOffset.UtcNow);
        return new(speakerId, reference, compatibility, content, duration, libraryFingerprint, bytes);
    }

    /// <summary>Determines whether the role's recording set has changed since training.</summary>
    public bool MatchesLibrary(IEnumerable<SpeakerVoiceClip> clips) => Metadata.LibraryFingerprint == Fingerprint(clips);

    /// <summary>Hashes the recording set independently of its display order and source information.</summary>
    public static string Fingerprint(IEnumerable<SpeakerVoiceClip> clips) => FingerprintHashes(clips.Select(clip => clip.Sha256));

    private static string FingerprintHashes(IEnumerable<string> hashes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var value in hashes.Order(StringComparer.Ordinal))
        {
            hash.AppendData(Convert.FromHexString(value));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
