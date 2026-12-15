namespace AegiNext.Media.Decoding;

/// <summary>
/// Independent raw video frames that are released by the caller. The information and pixel format do not include any display-related transformations.
/// </summary>
public interface IVideoFrame : IDisposable
{
    VideoFrameInfo Info { get; }

    /// <summary>
    /// Query the original and closely replicated layouts of specified planes.
    /// </summary>
    VideoPlaneInfo GetPlaneInfo(int index);

    /// <summary>
    /// Copy the valid pixel rows to the independent array owned by the caller.
    /// </summary>
    byte[] CopyPlane(int index);
}
