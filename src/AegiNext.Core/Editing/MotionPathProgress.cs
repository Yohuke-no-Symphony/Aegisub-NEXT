using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Editing;

/// <summary>The motion path has a natural content clock when there are no progress tracks, and it corresponds to an equivalent linear keyframe track.</summary>
public static class MotionPathProgress
{
    /// <summary>The natural progress is calculated based on the duration of the path, with both the starting and ending points remaining consistent throughout the path.</summary>
    public static double EvaluateNatural(MotionPath motion, MediaTime contentTime)
    {
        ArgumentNullException.ThrowIfNull(motion);
        if (motion.Duration <= MediaTime.Zero)
        {
            throw new ArgumentException("The motion path duration must be positive.", nameof(motion));
        }
        return Math.Clamp(((double)contentTime.Numerator / contentTime.Denominator) /
            ((double)motion.Duration.Numerator / motion.Duration.Denominator), 0, 1);
    }

    /// <summary>Create a track that is equivalent to the natural progress, and trim it to the current content interval based on the layer's time semantics.</summary>
    public static AnimationTrack CreateNaturalTrack(MotionPath motion)
    {
        ArgumentNullException.ThrowIfNull(motion);
        if (motion.Duration <= MediaTime.Zero)
        {
            throw new ArgumentException("The motion path duration must be positive.", nameof(motion));
        }
        return new(AnimationProperty.PATH_PROGRESS, [new(MediaTime.Zero, 0), new(motion.Duration, 1)]);
    }
}
