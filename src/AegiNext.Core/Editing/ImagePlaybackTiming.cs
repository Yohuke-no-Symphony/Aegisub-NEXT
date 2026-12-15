using System.Globalization;
using System.Numerics;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Editing;

/// <summary>Use independent source offsets and playback speeds to determine the timing of image content. Do not use standard layer animations for offsets.</summary>
public static class ImagePlaybackTiming
{
    /// <summary>Calculate the symbolic image source time corresponding to the project time; static images always return zero.</summary>
    public static MediaTime GetSourceTime(ProjectLayer layer, MediaTime projectTime)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return layer.Image?.Playback is { } playback
            ? playback.SourceOffset + Scale(projectTime - layer.Start, playback.Speed) : MediaTime.Zero;
    }

    /// <summary>When trimming the left boundary, move the source offset; keep the parts that have not been trimmed in phase with the images in the same project.</summary>
    public static ImagePlayback Crop(ImagePlayback playback, MediaTime startOffset)
    {
        ArgumentNullException.ThrowIfNull(playback);
        return startOffset == MediaTime.Zero ? playback : playback with { SourceOffset = playback.SourceOffset + Scale(startOffset, playback.Speed) };
    }

    /// <summary>Committing the result that cannot be represented accurately requires precise scaling of time in decimal form based on speed. Such results should not be committed.</summary>
    public static MediaTime Scale(MediaTime time, double speed)
    {
        if (!double.IsFinite(speed) || speed <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(speed));
        }
        if (time == MediaTime.Zero || speed == 1)
        {
            return time;
        }
        var parts = speed.ToString("R", CultureInfo.InvariantCulture).Split('E', 'e');
        var significand = parts[0];
        var point = significand.IndexOf('.');
        var fractionalDigits = point < 0 ? 0 : significand.Length - point - 1;
        var exponent = parts.Length == 1 ? 0 : int.Parse(parts[1], CultureInfo.InvariantCulture);
        var numerator = (BigInteger)time.Numerator * BigInteger.Parse(significand.Replace(".", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);
        var denominator = new BigInteger(time.Denominator);
        var power = exponent - fractionalDigits;
        if (power >= 0)
        {
            numerator *= BigInteger.Pow(10, power);
        }
        else
        {
            denominator *= BigInteger.Pow(10, -power);
        }
        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
        return new(checked((long)(numerator / divisor)), checked((long)(denominator / divisor)));
    }
}
