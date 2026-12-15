using AegiNext.Core.Timing;

namespace AegiNext.Media.Analysis;

/// <summary>Independent local waveform caches, where each uniformly sampled bucket stores the minimum and maximum values.</summary>
public sealed class WaveformData
{
    /// <summary>Copy and verify the minimum and maximum values of the alternating arrangement. The cache range uses project-based relative time.</summary>
    public WaveformData(WaveformAnalysisRequest request, float[] peaks)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(peaks);
        if (peaks.Length != request.BucketCount * 2)
        {
            throw new ArgumentException("The length of the waveform peak does not match the number of sampling buckets.", nameof(peaks));
        }

        var storage = peaks.ToArray();
        for (var index = 0; index < storage.Length; index += 2)
        {
            if (!float.IsFinite(storage[index]) || !float.IsFinite(storage[index + 1]) || storage[index] > storage[index + 1])
            {
                throw new ArgumentException("The peak value of the waveform must be finite, and the minimum value should not be greater than the maximum value.", nameof(peaks));
            }
        }

        Request = request;
        Peaks = storage;
    }

    public WaveformAnalysisRequest Request { get; }

    public MediaTime Start => Request.Start;

    public MediaTime Duration => Request.Duration;

    public MediaTime End => Request.End;

    public int SamplesPerBucket => Request.SamplesPerBucket;

    public int BucketCount => Request.BucketCount;

    public int PcmSampleRate { get; } = WaveformAnalyzer.SAMPLE_RATE;

    public ReadOnlyMemory<float> Peaks { get; }
}
