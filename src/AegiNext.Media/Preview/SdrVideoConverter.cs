using System.Globalization;
using AegiNext.Media.Decoding;

namespace AegiNext.Media.Preview;

/// <summary>
/// Export with fixed FFmpeg CPU color management, derived from sRGB BGRA8; perceptual mapping is only for display purposes and cannot be redirected to HDR.
/// </summary>
public sealed class SdrVideoConverter : IVideoPreviewConverter
{
    private readonly Lock gate = new();
    private readonly VideoPreviewHandle handle;
    private readonly SdrPreviewOptions options;
    private readonly uint requestFlags;

    /// <summary>
    /// Verify the native capabilities and library versions, and create a serial converter; do not read media or modify the development environment.
    /// </summary>
    public unsafe SdrVideoConverter(SdrPreviewOptions? options = null)
    {
        this.options = options ?? new();
        _ = GetBackendInfo();
        requestFlags = this.options.OptimizeForPlayback &&
            (NativeDecodeMethods.Features() & NativePreviewMethods.PLAYBACK_PREVIEW_FEATURE) != 0
            ? NativePreviewMethods.OPTIMIZE_FOR_PLAYBACK : 0;
        Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
        error.Clear();
        fixed (byte* errorPointer = error)
        {
            NativeDecodeError.ThrowIfFailed(NativePreviewMethods.Create(out var pointer, errorPointer, (uint)error.Length), error);
            handle = new(pointer);
        }
    }

    public static uint LiveConverterCount => NativePreviewMethods.LiveConverters();

    /// <summary>
    /// Verified the preview capabilities of ABI and SDR, as well as the compiled/running versions. The old native libraries clearly rejected this change, so no silent switch to a different backend was performed.
    /// </summary>
    public static unsafe SdrPreviewBackendInfo GetBackendInfo()
    {
        try
        {
            if (NativeDecodeMethods.AbiVersion() != NativeDecodeMethods.ABI_VERSION ||
                (NativeDecodeMethods.Features() & NativePreviewMethods.FEATURE) == 0)
            {
                throw new NotSupportedException("The native decoding library lacks the SDR preview capability. Please perform the Decoder build.");
            }

            FfmpegVideoDecoder.RequireCore();
            var info = new NativePreviewBackendInfo
            {
                structSize = (uint)sizeof(NativePreviewBackendInfo),
                abiVersion = NativeDecodeMethods.ABI_VERSION
            };
            Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
            error.Clear();
            fixed (byte* errorPointer = error)
            {
                NativeDecodeError.ThrowIfFailed(NativePreviewMethods.GetBackendInfo(ref info, errorPointer, (uint)error.Length), error);
            }

            if (info.compileSwscale != info.runtimeSwscale)
            {
                throw new NotSupportedException("The SDR conversion library version does not match the runtime version.");
            }

            return new(FormatVersion(info.compileSwscale), FormatVersion(info.runtimeSwscale));
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new NotSupportedException("Unable to load the SDR preview backend. Please perform the Decoder build for this platform.", exception);
        }
    }

    /// <inheritdoc />
    public SdrVideoFrame Convert(IVideoFrame frame, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);
            if (frame is not DecodedVideoFrame and not VideoFrameLease)
            {
                throw new NotSupportedException("This converter requires a decoded frame with native pixel data.");
            }

            var (width, height) = GetOutputSize(frame.Info);
            var pixels = new byte[checked(width * height * 4)];
            if (frame is DecodedVideoFrame decoded)
            {
                decoded.UseHandle(frameHandle => Render(frameHandle, ResolvedVideoColor.ResolveHandle(frameHandle), width, height, pixels));
            }
            else
            {
                ((VideoFrameLease)frame).UseHandle(frameHandle => Render(frameHandle, ResolvedVideoColor.ResolveHandle(frameHandle), width, height, pixels));
            }
            cancellationToken.ThrowIfCancellationRequested();
            return SdrVideoFrame.FromOwnedPixels(width, height, pixels);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            handle.Dispose();
        }
    }

    private (int Width, int Height) GetOutputSize(VideoFrameInfo frame)
    {
        var width = frame.Width - frame.CropLeft - frame.CropRight;
        var height = frame.Height - frame.CropTop - frame.CropBottom;
        var sar = frame.SampleAspectRatio;
        var displayWidth = width * (sar is null ? 1.0 : (double)sar.Numerator / sar.Denominator);
        var scale = Math.Min(1, Math.Min(options.MaximumWidth / displayWidth, (double)options.MaximumHeight / height));
        return (Math.Clamp((int)Math.Round(displayWidth * scale), 1, options.MaximumWidth),
            Math.Clamp((int)Math.Round(height * scale), 1, options.MaximumHeight));
    }

    private unsafe bool Render(DecodedFrameHandle frame, ResolvedVideoColor color, int width, int height, byte[] pixels)
    {
        var request = new NativePreviewRequest
        {
            structSize = (uint)sizeof(NativePreviewRequest),
            abiVersion = NativeDecodeMethods.ABI_VERSION,
            width = (uint)width,
            height = (uint)height,
            colorRange = color.Range,
            colorMatrix = color.Matrix,
            colorPrimaries = color.Primaries,
            colorTransfer = color.Transfer,
            chromaLocation = color.ChromaLocation,
            alphaMode = color.AlphaMode,
            flags = requestFlags
        };
        Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
        error.Clear();
        fixed (byte* destination = pixels)
        fixed (byte* errorPointer = error)
        {
            NativeDecodeError.ThrowIfFailed(NativePreviewMethods.Convert(handle, frame, ref request, destination,
                (ulong)pixels.Length, errorPointer, (uint)error.Length), error);
        }

        return true;
    }

    private static string FormatVersion(uint value)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{value >> 16}.{(value >> 8) & 255}.{value & 255}");
    }
}
