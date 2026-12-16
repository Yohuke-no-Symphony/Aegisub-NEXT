using System.Buffers.Binary;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

internal static class SpeakerVoicePcm
{
    private const int SAMPLE_RATE = 16_000;
    internal const int MAXIMUM_SECONDS = 30;
    private const int HEADER_BUDGET = 64 * 1024;
    internal const int MAXIMUM_FILE_BYTES = MAXIMUM_SECONDS * SAMPLE_RATE * sizeof(short) + HEADER_BUDGET;

    internal static MediaTime Duration(ReadOnlySpan<byte> bytes) =>
        new(GetData(bytes).Length / sizeof(short), SAMPLE_RATE);

    internal static ReadOnlySpan<byte> GetData(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 || bytes.Length > MAXIMUM_FILE_BYTES || !bytes[8..12].SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("The voice sample is not a valid PCM WAV.");
        }
        var rf64 = bytes[..4].SequenceEqual("RF64"u8);
        var riffLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (rf64 ? riffLength != uint.MaxValue : !bytes[..4].SequenceEqual("RIFF"u8) || riffLength != bytes.Length - 8)
        {
            throw new InvalidDataException("The file length declared for the voice sample WAV is invalid.");
        }

        var haveFormat = false;
        var extendedDataLength = -1L;
        var data = ReadOnlySpan<byte>.Empty;
        var offset = 12;
        while (offset < bytes.Length)
        {
            if (bytes.Length - offset < 8)
            {
                throw new InvalidDataException("The voice sample WAV does not have a complete header.");
            }
            var chunk = bytes[offset..];
            var chunkId = chunk[..4];
            var length = (long)BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            var isData = chunkId.SequenceEqual("data"u8);
            if (rf64 && isData && length == uint.MaxValue)
            {
                length = extendedDataLength;
            }
            var payload = bytes[(offset + 8)..];
            var padded = length + (length & 1);
            if (length < 0 || padded < 0 || padded > payload.Length)
            {
                throw new InvalidDataException("The length of the voice sample WAV is invalid.");
            }
            if (rf64 && chunkId.SequenceEqual("ds64"u8))
            {
                if (offset != 12 || length < 28 || BinaryPrimitives.ReadInt64LittleEndian(payload) != bytes.Length - 8)
                {
                    throw new InvalidDataException("The length of the voice sample RF64 is invalid.");
                }
                extendedDataLength = BinaryPrimitives.ReadInt64LittleEndian(payload[8..]);
            }
            else if (chunkId.SequenceEqual("fmt "u8))
            {
                if (haveFormat || length < 16 || BinaryPrimitives.ReadUInt16LittleEndian(payload) != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(payload[2..]) != 1 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]) != SAMPLE_RATE ||
                    BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]) != SAMPLE_RATE * sizeof(short) ||
                    BinaryPrimitives.ReadUInt16LittleEndian(payload[12..]) != sizeof(short) ||
                    BinaryPrimitives.ReadUInt16LittleEndian(payload[14..]) != 16)
                {
                    throw new InvalidDataException("Voice samples must use 16 kHz mono 16-bit PCM.");
                }
                haveFormat = true;
            }
            else if (isData)
            {
                if (!haveFormat || !data.IsEmpty || length is < sizeof(short) or > MAXIMUM_SECONDS * SAMPLE_RATE * sizeof(short) ||
                    (length & 1) != 0 || rf64 && length != extendedDataLength)
                {
                    throw new InvalidDataException("The voice sample must contain valid PCM audio, with a duration of up to 30 seconds.");
                }
                data = payload[..(int)length];
            }
            offset += 8 + (int)padded;
        }
        if (data.IsEmpty)
        {
            throw new InvalidDataException("The voice sample WAV lacks audio data.");
        }
        return data;
    }
}
