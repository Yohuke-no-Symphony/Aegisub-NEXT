using System.Collections.Immutable;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Media;

/// <summary>
/// Save the exact starting points of keyframes and candidates for keyframes; the time has been subtracted by the media time origin.
/// </summary>
public sealed class VideoTimingIndex
{
    private const int MAX_FRAME_COUNT = 2_000_000;

    public static int MaximumFrameCount => MAX_FRAME_COUNT;

    /// <summary>
    /// Creating a strictly increasing sequence of frame times. No extra frames are added, no sorting or repair operations are performed, and no use of average frame rates is allowed.
    /// </summary>
    public VideoTimingIndex(ImmutableArray<MediaTime> frameTimes, ImmutableArray<int> keyframes)
    {
        if (frameTimes.IsDefaultOrEmpty)
        {
            throw new ArgumentException("The video frame timing index cannot be empty.", nameof(frameTimes));
        }

        if (frameTimes.Length > MAX_FRAME_COUNT)
        {
            throw new ArgumentOutOfRangeException(nameof(frameTimes), $"The video frame index supports at most {MAX_FRAME_COUNT} frames.");
        }

        if (keyframes.IsDefault)
        {
            throw new ArgumentException("The keyframe index must be initialized.", nameof(keyframes));
        }

        for (var index = 1; index < frameTimes.Length; index++)
        {
            if (frameTimes[index] <= frameTimes[index - 1])
            {
                throw new ArgumentException($"The PTS of video frame {index} is not strictly increasing.", nameof(frameTimes));
            }
        }

        for (var index = 0; index < keyframes.Length; index++)
        {
            var frame = keyframes[index];
            if (frame < 0 || frame >= frameTimes.Length || (index > 0 && frame <= keyframes[index - 1]))
            {
                throw new ArgumentException("Keyframe indices must be strictly increasing and within the video frame range.", nameof(keyframes));
            }
        }

        FrameTimes = frameTimes;
        Keyframes = keyframes;
    }

    public ImmutableArray<MediaTime> FrameTimes { get; }

    public ImmutableArray<int> Keyframes { get; }

    /// <summary>
    /// Determine the actual frame where PTS occurs; for the end time, take the value of the previous frame when it coincides with the start time of the current frame. For times outside this range, use the first and last frames.
    /// </summary>
    public int FrameAtTime(MediaTime time, bool end = false)
    {
        var low = 0;
        var high = FrameTimes.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (FrameTimes[middle] < time || (!end && FrameTimes[middle] == time))
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return Math.Clamp(low - 1, 0, FrameTimes.Length - 1);
    }

    /// <summary>
    /// Select the closest keyframe candidate based on the frame number distance. When selecting equally spaced positions, use the previous candidate.
    /// </summary>
    public int NearestKeyframe(int frame)
    {
        ValidateFrame(frame);
        if (Keyframes.IsEmpty)
        {
            throw new InvalidOperationException("The video has no candidate keyframes.");
        }

        var low = 0;
        var high = Keyframes.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (Keyframes[middle] <= frame)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        if (low == 0)
        {
            return Keyframes[0];
        }

        if (low == Keyframes.Length)
        {
            return Keyframes[^1];
        }

        var previous = Keyframes[low - 1];
        var next = Keyframes[low];
        return next - frame < frame - previous ? next : previous;
    }

    /// <summary>
    /// Returns the exact starting point of a frame, which can be used as the beginning and end points for semi-open intervals.
    /// </summary>
    public MediaTime KeyframeBoundary(int frame)
    {
        ValidateFrame(frame);
        return FrameTimes[frame];
    }

    private void ValidateFrame(int frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frame, FrameTimes.Length);
    }
}
