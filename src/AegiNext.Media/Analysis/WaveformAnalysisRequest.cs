using AegiNext.Core.Timing;

namespace AegiNext.Media.Analysis;

/// <summary>Define bounded waveform ranges and peak time resolutions on a fixed project sample grid.</summary>
public sealed record WaveformAnalysisRequest
{
    public const int MAX_BUCKET_COUNT = 16384;

    /// <summary>Align the project relative to the starting point downward to the sampling buckets. The number of samples within each bucket must be a power of two.</summary>
    public WaveformAnalysisRequest(MediaTime start, int samplesPerBucket, int bucketCount,
        AudioAnalysisMode mode = AudioAnalysisMode.EXACT)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(start, MediaTime.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samplesPerBucket);
        if ((samplesPerBucket & (samplesPerBucket - 1)) != 0)
        {
            throw new ArgumentException("The number of samples in the waveform sampling bucket must be a power of two.", nameof(samplesPerBucket));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bucketCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bucketCount, MAX_BUCKET_COUNT);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        var sample = start.ToTimestamp(new(1, WaveformAnalyzer.SAMPLE_RATE), MediaTimeRounding.FLOOR).Value;
        Start = new(sample - sample % samplesPerBucket, WaveformAnalyzer.SAMPLE_RATE);
        SamplesPerBucket = samplesPerBucket;
        BucketCount = bucketCount;
        Mode = mode;
        Duration = new((long)samplesPerBucket * bucketCount, WaveformAnalyzer.SAMPLE_RATE);
        End = Start + Duration;
    }

    public MediaTime Start { get; }

    public MediaTime Duration { get; }

    public MediaTime End { get; }

    public int SamplesPerBucket { get; }

    public int BucketCount { get; }

    public AudioAnalysisMode Mode { get; }
}
