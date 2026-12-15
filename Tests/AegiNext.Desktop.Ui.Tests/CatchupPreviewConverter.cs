using AegiNext.Media.Decoding;
using AegiNext.Media.Preview;

namespace AegiNext.Desktop.Ui.Tests;

internal sealed class CatchupPreviewConverter : IVideoPreviewConverter
{
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int blockedMarker = -1;

    internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Block(byte marker) => Volatile.Write(ref blockedMarker, marker);
    internal void Release() => release.TrySetResult();

    /// <summary>Pause the conversion of the specified frame to verify the actual wiring of the expired image layers on the workbench.</summary>
    public SdrVideoFrame Convert(IVideoFrame frame, CancellationToken cancellationToken = default)
    {
        var marker = frame.CopyPlane(0)[0];
        if (marker == Volatile.Read(ref blockedMarker))
        {
            Entered.TrySetResult();
            release.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).GetAwaiter().GetResult();
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new(1, 1, [marker, marker, marker, 255]);
    }

    /// <inheritdoc />
    public void Dispose() => release.TrySetResult();
}
