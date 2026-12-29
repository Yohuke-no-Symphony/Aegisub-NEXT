namespace AegiNext.Koumori;

/// <summary>Generation probabilities before any gap bridging, edge pairing or deduplication.</summary>
public sealed class KoumoriGeneration
{
    private readonly List<float[]> blocks = [];
    private const int BLOCK_FRAMES = 1024;

    internal KoumoriGeneration(long firstFrame, int slotCount)
    {
        FirstSample = firstFrame * KoumoriAnalyzer.HOP_SAMPLES;
        SlotCount = slotCount;
    }

    public long FirstSample { get; }
    public int SlotCount { get; }
    public int FrameCount { get; private set; }

    internal void Append(ReadOnlySpan<float> values)
    {
        var stride = SlotCount * 3;
        if (values.Length % stride != 0)
        {
            throw new ArgumentException("Incomplete generation frame.", nameof(values));
        }
        while (!values.IsEmpty)
        {
            var offset = FrameCount % BLOCK_FRAMES;
            if (offset == 0)
            {
                blocks.Add(new float[BLOCK_FRAMES * stride]);
            }
            var count = Math.Min(BLOCK_FRAMES - offset, values.Length / stride);
            values[..(count * stride)].CopyTo(blocks[^1].AsSpan(offset * stride));
            FrameCount += count;
            values = values[(count * stride)..];
        }
    }

    /// <summary>Returns the generation head's scores at a media sample, independent of the snap head.</summary>
    public (float Coverage, float Start, float End) At(long sample, int slot)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sample, FirstSample);
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, SlotCount);
        var frame = checked((int)((sample - FirstSample) / KoumoriAnalyzer.HOP_SAMPLES));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frame, FrameCount);
        var block = blocks[frame / BLOCK_FRAMES];
        var i = (frame % BLOCK_FRAMES * SlotCount + slot) * 3;
        return (block[i], block[i + 1], block[i + 2]);
    }
}
