using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

internal static class SpeakerVoiceModelStore
{
    internal const string DIRECTORY = "voice-models";
    internal const string EXTENSION = ".aevm";
    private const int DIGEST_BYTES = 32;
    private static readonly UTF8Encoding utf8 = new(false, true);

    internal static void RequireDigest(string digest)
    {
        if (digest is null || digest.Length != DIGEST_BYTES * 2 || digest.AsSpan().ContainsAnyExcept("0123456789abcdef"))
        {
            throw new InvalidDataException("A voice model SHA-256 digest is invalid.");
        }
    }

    internal static string FileName(string digest)
    {
        RequireDigest(digest);
        return digest + EXTENSION;
    }

    internal static ImmutableArray<byte> Serialize(Guid owner, SpeakerVoiceModelCompatibility contract,
        SpeakerVoiceModelContent content, MediaTime duration, string libraryFingerprint, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, utf8, leaveOpen: true);
        writer.Write("AEVM"u8);
        writer.Write(1);
        writer.Write(owner.ToByteArray());
        writer.Write(contract.ModelId);
        writer.Write(Convert.FromHexString(contract.ModelSha256));
        writer.Write(contract.Dimension);
        writer.Write(contract.AlgorithmVersion);
        writer.Write(contract.PreprocessingVersion);
        writer.Write(contract.NormalizationVersion);
        writer.Write(contract.ExtractionVersion);
        writer.Write(Convert.FromHexString(libraryFingerprint));
        writer.Write(duration.Numerator);
        writer.Write(duration.Denominator);
        writer.Write(content.SampleHashes.Length);
        foreach (var component in content.Centroid)
        {
            writer.Write(component);
        }
        for (var index = 0; index < content.SampleHashes.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.Write(Convert.FromHexString(content.SampleHashes[index]));
            foreach (var component in content.Embeddings[index])
            {
                writer.Write(component);
            }
        }
        writer.Flush();
        return ImmutableCollectionsMarshal.AsImmutableArray(buffer.ToArray());
    }

    internal static SpeakerVoiceModel Deserialize(Guid speakerId, SpeakerVoiceModelReference reference, byte[] bytes,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        reference.Validate();
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != reference.Sha256)
        {
            throw new InvalidDataException("The voice model digest does not match the manifest.");
        }
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream, utf8);
            if (!reader.ReadBytes(4).AsSpan().SequenceEqual("AEVM"u8) || reader.ReadInt32() != 1 ||
                new Guid(reader.ReadBytes(16)) != speakerId)
            {
                throw new InvalidDataException("The voice model format, version or owner is invalid.");
            }
            var contract = new SpeakerVoiceModelCompatibility(reader.ReadString(), ReadHash(reader), reader.ReadInt32(),
                reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            contract.Validate();
            var fingerprint = ReadHash(reader);
            var duration = new MediaTime(reader.ReadInt64(), reader.ReadInt64());
            var count = reader.ReadInt32();
            var sampleBytes = DIGEST_BYTES + (long)contract.Dimension * sizeof(float);
            if (count < 1 || checked(count * sampleBytes + (long)contract.Dimension * sizeof(float)) != stream.Length - stream.Position)
            {
                throw new InvalidDataException("The voice model vector table has an invalid shape.");
            }
            var centroid = ReadVector(reader, contract.Dimension);
            var hashes = ImmutableArray.CreateBuilder<string>(count);
            var vectors = ImmutableArray.CreateBuilder<ImmutableArray<float>>(count);
            for (var index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hashes.Add(ReadHash(reader));
                vectors.Add(ReadVector(reader, contract.Dimension));
            }
            var content = SpeakerVoiceModelContent.Build(hashes.MoveToImmutable(), vectors.MoveToImmutable(), contract.Dimension, cancellationToken);
            if (!centroid.AsSpan().SequenceEqual(content.Centroid.AsSpan()))
            {
                throw new InvalidDataException("The voice model centroid does not match the sample vectors.");
            }
            return new(speakerId, reference, contract, content, duration, fingerprint, ImmutableCollectionsMarshal.AsImmutableArray(bytes));
        }
        catch (Exception error) when (error is IOException or ArgumentException or FormatException or OverflowException)
        {
            throw new InvalidDataException("The voice model is corrupt.", error);
        }
    }

    private static ImmutableArray<float> ReadVector(BinaryReader reader, int dimension)
    {
        var vector = ImmutableArray.CreateBuilder<float>(dimension);
        for (var i = 0; i < dimension; i++)
        {
            vector.Add(reader.ReadSingle());
        }
        return vector.MoveToImmutable();
    }

    private static string ReadHash(BinaryReader reader)
    {
        var digest = Convert.ToHexStringLower(reader.ReadBytes(DIGEST_BYTES));
        RequireDigest(digest);
        return digest;
    }
}
