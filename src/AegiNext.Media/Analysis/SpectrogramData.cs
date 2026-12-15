using AegiNext.Core.Timing;

namespace AegiNext.Media.Analysis;

/// <summary>
/// The bounded spectrum diagram cache; the frequency rows range from low to high, with columns covering the project time interval. FFT is located at the center of each column.
/// </summary>
public sealed class SpectrogramData
{
    /// <summary>
    /// Create a separate cache, with brightness arranged in the form of frequency × width + column.
    /// </summary>
    public SpectrogramData(int width, int height, MediaTime duration, byte[] levels, float[] waveform)
        : this(width, height, MediaTime.Zero, GetColumnDuration(width, duration), levels, waveform, false)
    {
    }

    /// <summary>Establish a local spectrum; each column is represented by the center of the interval at FFT. The coarse columns only provide an overview of the samples, and the step size is independent of the waveform resolution.</summary>
    public SpectrogramData(int width, int height, MediaTime start, MediaTime columnDuration, byte[] levels)
        : this(width, height, start, columnDuration, levels, [], false)
    {
    }

    internal static SpectrogramData FromOwnedLevels(int width, int height, MediaTime start, MediaTime columnDuration, byte[] levels)
    {
        return new(width, height, start, columnDuration, levels, [], true);
    }

    private SpectrogramData(int width, int height, MediaTime start, MediaTime columnDuration, byte[] levels, float[] waveform,
        bool ownsLevels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentNullException.ThrowIfNull(waveform);
        if (width > 32768 || height > 512 || columnDuration <= MediaTime.Zero ||
            levels.Length != checked(width * height) || waveform.Length != 0 && waveform.Length != checked(width * 2))
        {
            throw new ArgumentException("The cache size, time, or data length is invalid.");
        }

        Width = width;
        Height = height;
        Start = start;
        ColumnDuration = columnDuration;
        Duration = columnDuration * width;
        Levels = ownsLevels ? levels : levels.ToArray();
        Waveform = waveform.ToArray();
    }

    public int Width { get; }

    public int Height { get; }

    public MediaTime Duration { get; }

    public MediaTime Start { get; }

    public MediaTime End => Start + Duration;

    public MediaTime ColumnDuration { get; }

    public ReadOnlyMemory<byte> Levels { get; }

    public ReadOnlyMemory<float> Waveform { get; }

    private static MediaTime GetColumnDuration(int width, MediaTime duration)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        return duration / width;
    }
}
