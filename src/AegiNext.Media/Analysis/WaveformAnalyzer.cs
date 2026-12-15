using AegiNext.Core.Timing;
using AegiNext.Media.Audio;

namespace AegiNext.Media.Analysis;

/// <summary>Perform streaming analysis of local peaks using the fixed PCM format. The display resolution is determined by the size of the sampling buckets.</summary>
public static class WaveformAnalyzer
{
    public const int SAMPLE_RATE = 48000;
    private static readonly MediaTimeBase sampleTimeBase = new(1, SAMPLE_RATE);

    /// <summary>Open the independent decoder in the background and locate it within the specified waveform range, without affecting playback or spectrogram analysis.</summary>
    public static Task<WaveformData> AnalyzeFileAsync(string path, int streamIndex, MediaTime origin,
        WaveformAnalysisRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() =>
        {
            using var source = FfmpegAudioDecoder.Open(path, streamIndex, new(SAMPLE_RATE, 1), cancellationToken);
            source.Seek(origin + request.Start, cancellationToken);
            return Analyze(source, origin, request, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Cut the half-open range according to the timestamp by block, and retain the peak values and time gaps. Do not locate or take over the incoming source.</summary>
    public static WaveformData Analyze(IAudioSampleSource source, MediaTime origin, WaveformAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        return Analyze(source, origin, request, static () => { }, cancellationToken);
    }

    internal static WaveformData Analyze(IAudioSampleSource source, MediaTime origin, WaveformAnalysisRequest request,
        Action checkRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        if (source.Format.SampleRate != SAMPLE_RATE || source.Format.Channels != 1)
        {
            throw new ArgumentException("Waveform analysis requires 48 kHz mono PCM.", nameof(source));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var peaks = new float[request.BucketCount * 2];
        var sampleCount = (long)request.SamplesPerBucket * request.BucketCount;
        var start = origin + request.Start;
        var end = origin + request.End;
        MediaTime? expected = null;
        while (source.Read(cancellationToken) is { } block)
        {
            checkRequest();
            cancellationToken.ThrowIfCancellationRequested();
            if (block.Format != source.Format)
            {
                throw new InvalidDataException("The block format in PCM does not match the waveform analysis source declaration.");
            }

            if (expected is { } expectedStart && block.Start < expectedStart)
            {
                throw new InvalidDataException("PCM block timestamps overlap or go backwards.");
            }

            if (block.Start >= end)
            {
                break;
            }

            var blockEnd = block.Start + new MediaTime(block.FrameCount, SAMPLE_RATE);
            expected = blockEnd;
            var samples = block.Samples.Span;
            var blockOffset = (block.Start - start).ToTimestamp(sampleTimeBase, MediaTimeRounding.FLOOR).Value;
            if (blockOffset <= -samples.Length)
            {
                continue;
            }

            var first = (int)Math.Max(0, -blockOffset);
            var last = (int)Math.Min(samples.Length, sampleCount - blockOffset);
            for (var index = first; index < last; index++)
            {
                if ((index & 1023) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    checkRequest();
                }

                var sample = samples[index];
                if (!float.IsFinite(sample))
                {
                    throw new InvalidDataException("PCM contains non-finite samples.");
                }

                var bucket = (int)((blockOffset + index) / request.SamplesPerBucket);
                peaks[bucket * 2] = Math.Min(peaks[bucket * 2], sample);
                peaks[bucket * 2 + 1] = Math.Max(peaks[bucket * 2 + 1], sample);
            }

            if (blockEnd >= end)
            {
                break;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        checkRequest();
        var result = new WaveformData(request, peaks);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
