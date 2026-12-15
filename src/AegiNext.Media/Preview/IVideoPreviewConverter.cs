using AegiNext.Media.Decoding;

namespace AegiNext.Media.Preview;

/// <summary>
/// Derive a separate SDR display image from the borrowed original frame. No ownership of the source frame is claimed, and no encoding input is provided.
/// </summary>
public interface IVideoPreviewConverter : IDisposable
{
    /// <summary>
    /// Synchronous conversion of borrowed frames is performed. The caller is responsible for executing this process in parallel in the background, and releasing the original frame after the operation is completed.
    /// </summary>
    SdrVideoFrame Convert(IVideoFrame frame, CancellationToken cancellationToken = default);

    /// <summary>Convert the borrowed frames to have a visible display range. By default, the original frames are used for conversion. The synthesizer can retain this range for reuse in background scenes.</summary>
    SdrVideoFrame Convert(PositionedVideoFrame frame, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return Convert(frame.Frame, cancellationToken);
    }

    /// <summary>Return the prepared images along with the associated pixel data stored in memory. The synthesizer should include separate background images, and the shared arrays should be deduplicated.</summary>
    long GetRetainedBytes(SdrVideoFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return frame.Pixels.Length;
    }
}
