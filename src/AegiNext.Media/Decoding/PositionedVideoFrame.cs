using AegiNext.Core.Timing;

namespace AegiNext.Media.Decoding;

/// <summary>
/// The system maintains the display frame and the boundary of the next real frame; no end time is generated for the last frame.
/// </summary>
public sealed class PositionedVideoFrame : IDisposable
{
    private IVideoFrame? frame;

    /// <summary>
    /// Take the responsibility for releasing the frame, and record the original media time and boundary conditions.
    /// </summary>
    public PositionedVideoFrame(IVideoFrame frame, MediaTime time, MediaTime? nextFrameTime,
        bool isBeforeFirst = false, bool reachedEnd = false)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (nextFrameTime is { } next && next <= time)
        {
            throw new ArgumentOutOfRangeException(nameof(nextFrameTime));
        }

        if (reachedEnd && nextFrameTime is not null)
        {
            throw new ArgumentException("A frame marked EOF cannot also have a next-frame boundary.", nameof(reachedEnd));
        }

        this.frame = frame;
        Time = time;
        NextFrameTime = nextFrameTime;
        IsBeforeFirst = isBeforeFirst;
        ReachedEnd = reachedEnd;
    }

    public IVideoFrame Frame => Volatile.Read(ref frame) ?? throw new ObjectDisposedException(nameof(PositionedVideoFrame));

    public MediaTime Time { get; }

    public MediaTime? NextFrameTime { get; }

    public bool IsBeforeFirst { get; }

    public bool ReachedEnd { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Interlocked.Exchange(ref frame, null)?.Dispose();
    }

    internal IVideoFrame DetachFrame()
    {
        return Interlocked.Exchange(ref frame, null) ?? throw new ObjectDisposedException(nameof(PositionedVideoFrame));
    }
}
