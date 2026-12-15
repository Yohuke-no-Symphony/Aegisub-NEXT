using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Rendering.Images;

/// <summary>Decoded dimensions and complete frame sequence. The number of repetitions does not include the first play; -1 indicates infinite repetition.</summary>
public sealed record ImageMetadata
{
    private readonly ImmutableArray<MediaTime> frameEnds;

    /// <summary>Establish an ordered sequence of frame boundaries, so that binary search can be used during playback.</summary>
    public ImageMetadata(int width, int height, ImmutableArray<MediaTime> frameDurations, int repetitionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (frameDurations.IsDefaultOrEmpty || frameDurations.Any(value => value < MediaTime.Zero) ||
            (frameDurations.Length > 1 && frameDurations.Any(value => value == MediaTime.Zero)))
        {
            throw new ArgumentException("The image frame duration is invalid.", nameof(frameDurations));
        }
        Width = width;
        Height = height;
        FrameDurations = frameDurations;
        RepetitionCount = repetitionCount;
        var ends = ImmutableArray.CreateBuilder<MediaTime>(frameDurations.Length);
        var end = MediaTime.Zero;
        foreach (var duration in frameDurations)
        {
            end += duration;
            ends.Add(end);
        }
        frameEnds = ends.MoveToImmutable();
    }

    public int Width { get; }
    public int Height { get; }
    public ImmutableArray<MediaTime> FrameDurations { get; }
    public int RepetitionCount { get; init; }
    public int FrameCount => FrameDurations.Length;
    public bool IsAnimated => FrameCount > 1;
    public MediaTime Duration => frameEnds[^1];

    /// <summary>Select frames based on the interval between half-frames. The negative source time is maintained until the first frame is played; when playback ends, the last frame is retained.</summary>
    public int GetFrameIndex(MediaTime sourceTime, ImagePlaybackMode mode)
    {
        if (!IsAnimated || sourceTime <= MediaTime.Zero)
        {
            return 0;
        }

        var duration = Duration;
        var repeats = mode switch
        {
            ImagePlaybackMode.LOOP => -1,
            ImagePlaybackMode.FILE => RepetitionCount,
            ImagePlaybackMode.ONCE => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        if (repeats >= 0 && sourceTime >= duration * ((long)repeats + 1))
        {
            return FrameCount - 1;
        }

        var numerator = (System.Numerics.BigInteger)sourceTime.Numerator * duration.Denominator;
        var denominator = (System.Numerics.BigInteger)sourceTime.Denominator * duration.Numerator;
        var remainder = numerator % denominator;
        var commonDenominator = (System.Numerics.BigInteger)sourceTime.Denominator * duration.Denominator;
        var divisor = System.Numerics.BigInteger.GreatestCommonDivisor(remainder, commonDenominator);
        var localTime = new MediaTime(checked((long)(remainder / divisor)), checked((long)(commonDenominator / divisor)));
        var lower = 0;
        var upper = FrameCount - 1;
        while (lower < upper)
        {
            var middle = lower + (upper - lower) / 2;
            if (localTime < frameEnds[middle])
            {
                upper = middle;
            }
            else
            {
                lower = middle + 1;
            }
        }
        return lower;
    }
}
