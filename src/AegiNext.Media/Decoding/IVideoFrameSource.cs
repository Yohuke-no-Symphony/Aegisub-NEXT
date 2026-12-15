using AegiNext.Core.Timing;

namespace AegiNext.Media.Decoding;

/// <summary>
/// It provides the original frames with accurate time information. The frames that are successfully obtained belong to the caller.
/// </summary>
public interface IVideoFrameSource : IDisposable
{
    /// <summary>
    /// Proceed to read the next frame in sequence; duplicate frames of the same PTS have been merged.
    /// </summary>
    PositionedVideoFrame? ReadFrame(CancellationToken cancellationToken = default);

    /// <summary>
    /// The frame where the target time is located is displayed. The original PTS value is unknown or backward, resulting in a clear error message.
    /// </summary>
    PositionedVideoFrame? SeekFrame(MediaTime target, CancellationToken cancellationToken = default);

    /// <summary>
    /// During positioning, it is allowed to abandon outdated requests between complete frame reads. The predicates must be efficient and thread-safe; they should not cause the underlying decoder to terminate.
    /// Inter-frame abort mechanisms are not supported. By default, only a check is performed before the process begins. The caller must still refuse to accept any outdated results that are returned.
    /// </summary>
    PositionedVideoFrame? SeekFrame(MediaTime target, Func<bool> isSuperseded, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isSuperseded);
        cancellationToken.ThrowIfCancellationRequested();
        if (isSuperseded())
        {
            throw new OperationCanceledException("A newer request superseded the video seek.");
        }

        return SeekFrame(target, cancellationToken);
    }

    /// <summary>
    /// Notified that the current location request is no longer valid. It is necessary to allow concurrent operations with location tracking, without waiting for read locks to complete. The session should not be terminated during this process.
    /// The implementation of native inter-frame suspension is not supported, and no action is required from the caller. The caller still needs to check the delivery between generations.
    /// </summary>
    void SupersedeSeek()
    {
    }

    /// <summary>
    /// Requesting collaboration from the terminal to cancel operations. This method is not used for general pauses or redirects.
    /// </summary>
    void Cancel();
}
