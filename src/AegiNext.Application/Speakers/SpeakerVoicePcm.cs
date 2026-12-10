using System.Buffers.Binary;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

internal static class SpeakerVoicePcm
{
    private const int SAMPLE_RATE = 16_000;
    private const int MAXIMUM_SECONDS = 30;
    private const int HEADER_BUDGET = 64 * 1024;
    internal const int MAXIMUM_FILE_BYTES = MAXIMUM_SECONDS * SAMPLE_RATE * sizeof(short) + HEADER_BUDGET;

    internal static MediaTime Duration(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 || bytes.Length > MAXIMUM_FILE_BYTES || !bytes[8..12].SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("声样不是有效的 PCM WAV。");
        }
        var rf64 = bytes[..4].SequenceEqual("RF64"u8);
        var riffLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (rf64 ? riffLength != uint.MaxValue : !bytes[..4].SequenceEqual("RIFF"u8) || riffLength != bytes.Length - 8)
        {
            throw new InvalidDataException("声样 WAV 声明的文件长度无效。");
        }

        var haveFormat = false;
        var extendedDataLength = -1L;
        var sampleCount = 0;
        var offset = 12;
        while (offset < bytes.Length)
        {
            if (bytes.Length - offset < 8)
            {
                throw new InvalidDataException("声样 WAV 区块头不完整。");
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
                throw new InvalidDataException("声样 WAV 区块长度无效。");
            }
            if (rf64 && chunkId.SequenceEqual("ds64"u8))
            {
                if (offset != 12 || length < 28 || BinaryPrimitives.ReadInt64LittleEndian(payload) != bytes.Length - 8)
                {
                    throw new InvalidDataException("声样 RF64 长度无效。");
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
                    throw new InvalidDataException("声样必须使用 16 kHz 单声道 16 位 PCM。");
                }
                haveFormat = true;
            }
            else if (isData)
            {
                if (!haveFormat || sampleCount != 0 || length is < 3 * SAMPLE_RATE * sizeof(short) or > MAXIMUM_SECONDS * SAMPLE_RATE * sizeof(short) ||
                    (length & 1) != 0 || rf64 && length != extendedDataLength)
                {
                    throw new InvalidDataException("声样必须含有 3 至 30 秒有效的 PCM 音频。");
                }
                sampleCount = (int)(length / sizeof(short));
            }
            offset += 8 + (int)padded;
        }
        if (sampleCount == 0)
        {
            throw new InvalidDataException("声样 WAV 缺少音频数据。");
        }
        return new(sampleCount, SAMPLE_RATE);
    }
}
