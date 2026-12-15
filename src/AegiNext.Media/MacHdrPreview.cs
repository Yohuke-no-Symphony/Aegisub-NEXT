using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace AegiNext.Media;

/// <summary>
/// macOS Native HDR Preview session. Actions such as creation, presentation, verification, and normal release should be performed by the UI main thread.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacHdrPreview : IDisposable
{
    private const int ERROR_CAPACITY = 1024;
    private readonly MacHdrHandle handle;

    private MacHdrPreview(MacHdrHandle handle, nint view)
    {
        this.handle = handle;
        View = view;
    }

    public nint View { get; }

    /// <summary>
    /// Query the number of active native sessions to determine whether normal release is completed.
    /// </summary>
    public static uint GetLiveContextCount()
    {
        return NativeHdrMethods.LiveContexts();
    }

    /// <summary>
    /// Creates a preview session with NSViews. The caller only borrows the View, and cannot release it independently.
    /// </summary>
    public static unsafe MacHdrPreview Create()
    {
        if (NativeHdrMethods.AbiVersion() != NativeHdrMethods.ABI_VERSION)
        {
            throw new InvalidOperationException("The native media library ABI version does not match.");
        }

        Span<byte> error = stackalloc byte[ERROR_CAPACITY];
        error.Clear();
        fixed (byte* errorPointer = error)
        {
            var code = NativeHdrMethods.Create(out var context, out var view, errorPointer, ERROR_CAPACITY);
            ThrowOnFailure(code, error);
            var handle = new MacHdrHandle(context);
            if (handle.IsInvalid || view == 0)
            {
                handle.Dispose();
                throw new InvalidOperationException("The native media library did not return a valid view.");
            }

            return new(handle, view);
        }
    }

    /// <summary>
    /// Synchronously copy and commit frames; returns null when the view is not attached or cannot be presented, without retaining the managed buffer pointer.
    /// </summary>
    public unsafe HdrPreviewStatus? Present(HdrFrame frame)
    {
        ObjectDisposedException.ThrowIf(handle.IsClosed, this);
        ArgumentNullException.ThrowIfNull(frame);
        var status = new NativeHdrStatus
        {
            structSize = (uint)Marshal.SizeOf<NativeHdrStatus>(),
            abiVersion = NativeHdrMethods.ABI_VERSION
        };
        Span<byte> error = stackalloc byte[ERROR_CAPACITY];
        error.Clear();
        fixed (Half* pixels = frame.Pixels)
        fixed (byte* errorPointer = error)
        {
            var code = NativeHdrMethods.Present(handle, pixels, (ulong)frame.Info.ByteCount,
                (uint)frame.Info.Width, (uint)frame.Info.Height, (uint)frame.Info.RowBytes,
                frame.Info.ReferenceWhiteNits, frame.SourcePeakNits, ref status, errorPointer, ERROR_CAPACITY);
            if (code == NativeHdrMethods.NOT_READY)
            {
                return null;
            }

            ThrowOnFailure(code, error);
            return new(status);
        }
    }

    /// <summary>
    /// Perform native GPU upload/readback and off-screen color transform value verification.
    /// </summary>
    public unsafe HdrVerificationResult VerifyGpuPipeline()
    {
        ObjectDisposedException.ThrowIf(handle.IsClosed, this);
        var result = new NativeHdrVerification
        {
            structSize = (uint)Marshal.SizeOf<NativeHdrVerification>(),
            abiVersion = NativeHdrMethods.ABI_VERSION
        };
        Span<byte> error = stackalloc byte[ERROR_CAPACITY];
        error.Clear();
        fixed (byte* errorPointer = error)
        {
            var code = NativeHdrMethods.Verify(handle, ref result, errorPointer, ERROR_CAPACITY);
            ThrowOnFailure(code, error);
            return new(result);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        handle.Dispose();
    }

    private static void ThrowOnFailure(int code, ReadOnlySpan<byte> error)
    {
        if (code == 0)
        {
            return;
        }

        var terminator = error.IndexOf((byte)0);
        var message = System.Text.Encoding.UTF8.GetString(terminator < 0 ? error : error[..terminator]);
        throw new InvalidOperationException($"Native HDR preview error {code}: {message}");
    }
}
