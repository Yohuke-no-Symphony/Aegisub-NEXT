using AegiNext.Core.Timing;

namespace AegiNext.Media.Decoding;

/// <summary>
/// Sequential decoding and keyframe positioning agreements; operations other than cancellation are executed serially by the holder.
/// </summary>
public interface IVideoDecoder : IDisposable
{
    MediaTimeBase StreamTimeBase { get; }

    /// <summary>
    /// Read the independent original frame. In normal cases, EOF returns null.
    /// </summary>
    IVideoFrame? ReadFrame(CancellationToken cancellationToken = default);

    /// <summary>
    /// Move the keyframe forward according to the original media time; subsequent frames still need to be decoded and selected for display.
    /// </summary>
    void SeekToKeyFrame(MediaTime target, CancellationToken cancellationToken = default);

    /// <summary>
    /// Requesting the terminal to cooperate in canceling the operation can be done concurrently with reading or positioning processes.
    /// </summary>
    void Cancel();
}
