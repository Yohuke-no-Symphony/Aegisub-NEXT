using AegiNext.Core.Timing;

namespace AegiNext.Media.Audio;

/// <summary>
/// Stream the individual PCM blocks according to the original media timing. Disabling this feature will permanently terminate the source.
/// </summary>
public interface IAudioSampleSource : IDisposable
{
    AudioSampleFormat Format { get; }

    /// <summary>
    /// Read the next bounded PCM block. Returns null when the file ends as expected.
    /// </summary>
    AudioSampleBlock? Read(CancellationToken cancellationToken = default);

    /// <summary>
    /// Decoding is retracted to close to the target value, and samples that are earlier than the target value are discarded during subsequent processing.
    /// </summary>
    void Seek(MediaTime target, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancel any ongoing decoding or positioning processes requested by any thread.
    /// </summary>
    void Cancel();
}
