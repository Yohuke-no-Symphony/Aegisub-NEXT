using AegiNext.Media.Decoding;

namespace AegiNext.Media.Playback;

/// <summary>
/// Holds the frames that have been displayed once. It is the responsibility of the consumer to release them after they are read from the session.
/// </summary>
public sealed class VideoPresentation : IDisposable
{
    private readonly Action? released;
    private int disposed;

    /// <summary>
    /// Take possession of the frame for positioning purposes, and record its session identifier.
    /// </summary>
    public VideoPresentation(PositionedVideoFrame positionedFrame, long generation)
        : this(positionedFrame, generation, null)
    {
    }

    internal VideoPresentation(PositionedVideoFrame positionedFrame, long generation, Action? released)
    {
        ArgumentNullException.ThrowIfNull(positionedFrame);
        ArgumentOutOfRangeException.ThrowIfNegative(generation);
        PositionedFrame = positionedFrame;
        Generation = generation;
        this.released = released;
    }

    public PositionedVideoFrame PositionedFrame { get; }

    public long Generation { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            try
            {
                PositionedFrame.Dispose();
            }
            finally
            {
                released?.Invoke();
            }
        }
    }
}
