using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Application.Speakers;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerEmbeddingCacheEntry
{
    private const int HASH_SIZE = SHA256.HashSizeInBytes;
    private const int HEADER_SIZE = 8 + HASH_SIZE * 2 + sizeof(int);
    private static ReadOnlySpan<byte> Magic => "AEMB0001"u8;

    internal static string Key(string sampleHash, SpeakerVoiceModelCompatibility model)
    {
        var input = FormattableString.Invariant(
            $"aemb-v1/{model.ModelId}/{model.ModelSha256}/{model.Dimension}/{model.AlgorithmVersion}/{model.PreprocessingVersion}/{model.NormalizationVersion}/{model.ExtractionVersion}/{sampleHash.ToLowerInvariant()}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    internal static bool IsDigest(ReadOnlySpan<char> text) =>
        text.Length == HASH_SIZE * 2 && !text.ContainsAnyExcept("0123456789abcdefABCDEF");

    internal static byte[]? Encode(string sample, string key, int dimension, float[] vector)
    {
        if (dimension > 0 && vector.Length != dimension || !IsNormalized(vector))
        {
            return null;
        }
        var bytes = new byte[checked(HEADER_SIZE + sizeof(float) * vector.Length + HASH_SIZE)];
        Magic.CopyTo(bytes);
        Convert.FromHexString(sample).CopyTo(bytes, Magic.Length);
        Convert.FromHexString(key).CopyTo(bytes, Magic.Length + HASH_SIZE);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(HEADER_SIZE - sizeof(int)), vector.Length);
        for (var i = 0; i < vector.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(HEADER_SIZE + sizeof(float) * i), vector[i]);
        }
        SHA256.HashData(bytes.AsSpan(..^HASH_SIZE), bytes.AsSpan(^HASH_SIZE..));
        return bytes;
    }

    internal static string? ReadSample(FileStream stream)
    {
        Span<byte> header = stackalloc byte[HEADER_SIZE];
        stream.ReadExactly(header);
        return header.StartsWith(Magic) ? Convert.ToHexStringLower(header.Slice(Magic.Length, HASH_SIZE)) : null;
    }

    internal static float[]? Decode(FileStream stream, string sample, string key, int dimension)
    {
        Span<byte> header = stackalloc byte[HEADER_SIZE];
        stream.ReadExactly(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header[^sizeof(int)..]);
        if (!header.StartsWith(Magic) || length <= 0 || dimension > 0 && length != dimension ||
            stream.Length != HEADER_SIZE + (long)length * sizeof(float) + HASH_SIZE ||
            !header.Slice(Magic.Length, HASH_SIZE).SequenceEqual(Convert.FromHexString(sample)) ||
            !header.Slice(Magic.Length + HASH_SIZE, HASH_SIZE).SequenceEqual(Convert.FromHexString(key)))
        {
            return null;
        }
        var payload = new byte[checked(length * sizeof(float))];
        stream.ReadExactly(payload);
        Span<byte> checksum = stackalloc byte[HASH_SIZE];
        stream.ReadExactly(checksum);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        hash.AppendData(payload);
        if (!checksum.SequenceEqual(hash.GetHashAndReset()))
        {
            return null;
        }
        var vector = new float[length];
        for (var i = 0; i < length; i++)
        {
            vector[i] = BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(i * sizeof(float)));
        }
        return IsNormalized(vector) ? vector : null;
    }

    private static bool IsNormalized(float[] vector)
    {
        var norm = 0d;
        foreach (var value in vector)
        {
            norm += (double)value * value;
        }
        return Math.Abs(Math.Sqrt(norm) - 1) <= 1e-5;
    }
}
