using System.Diagnostics.CodeAnalysis;
using AegiNext.Core.Timing;

namespace AegiNext.Media.Decoding;

/// <summary>
/// A local file-based video decoder. It reads data in the call thread. This mode is collaborative in nature, and it will terminate any ongoing sessions that have been initiated.
/// </summary>
public sealed class FfmpegVideoDecoder : IVideoDecoder
{
    private readonly VideoDecoderHandle handle;
    private readonly Lock gate = new();
    private VideoDecodeSessionInfo sessionInfo = new(VideoDecodeMode.Auto, VideoDecoderBackend.Software, false, "", 0, 0);

    private FfmpegVideoDecoder(VideoDecoderHandle handle, MediaTimeBase streamTimeBase)
    {
        this.handle = handle;
        StreamTimeBase = streamTimeBase;
        RefreshSessionInfo();
    }

    public MediaTimeBase StreamTimeBase { get; }

    /// <summary>The latest snapshot of the session where native operations have been completed; reading without waiting for decoding.</summary>
    public VideoDecodeSessionInfo SessionInfo => Volatile.Read(ref sessionInfo);

    /// <summary>Query the shared core identity of the native decoding module, so that other media modules can verify runtime consistency.</summary>
    public static MediaCoreInfo GetCoreInfo()
    {
        return new(NativeDecodeMethods.CoreVersion(), NativeDecodeMethods.CoreCapabilities());
    }

    /// <summary>
    /// Verifying C ABI with the compiled/Running FFmpeg version, returning backend identity.
    /// </summary>
    public static unsafe DecoderBackendInfo GetBackendInfo()
    {
        if (NativeDecodeMethods.AbiVersion() != NativeDecodeMethods.ABI_VERSION)
        {
            throw new InvalidOperationException("The native video decoder ABI version does not match.");
        }

        RequireCore();
        var info = new NativeDecodeBackendInfo { structSize = (uint)sizeof(NativeDecodeBackendInfo), abiVersion = NativeDecodeMethods.ABI_VERSION };
        Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
        error.Clear();
        fixed (byte* errorPointer = error)
        {
            NativeDecodeError.ThrowIfFailed(NativeDecodeMethods.GetBackendInfo(ref info, errorPointer, (uint)error.Length), error);
        }

        if (info.compileAvformat != info.runtimeAvformat || info.compileAvcodec != info.runtimeAvcodec || info.compileAvutil != info.runtimeAvutil)
        {
            throw new InvalidOperationException("The native decoder library has mismatched compile-time and runtime versions.");
        }

        return new(NativeDecodeError.ReadText(new(info.releaseVersion, 32)), ReadVersion(info.runtimeAvformat), ReadVersion(info.runtimeAvcodec), ReadVersion(info.runtimeAvutil));
    }

    /// <summary>
    /// Open the specified absolute video stream index of the local file. All allocated resources will be released if the operation fails or is cancelled.
    /// </summary>
    public static FfmpegVideoDecoder Open(string filePath, int videoStreamIndex, CancellationToken cancellationToken = default)
    {
        return Open(filePath, videoStreamIndex, new(), cancellationToken);
    }

    /// <summary>Enable the local video using the immutable backend strategy. The automatic mode before the first frame can be restored.</summary>
    public static unsafe FfmpegVideoDecoder Open(string filePath, int videoStreamIndex, VideoDecoderOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Mode) || !Enum.IsDefined(options.Workload))
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegative(videoStreamIndex);
        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.GetFullPath(filePath);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The video file does not exist.", path);
        }

        _ = GetBackendInfo();
        RequireSeekFeature();
        Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
        error.Clear();
        fixed (byte* errorPointer = error)
        {
            var nativeOptions = new NativeDecoderOptions
            {
                structSize = (uint)sizeof(NativeDecoderOptions), abiVersion = NativeDecodeMethods.ABI_VERSION,
                mode = (uint)options.Mode, workload = (uint)options.Workload
            };
            var code = NativeDecodeMethods.CreateWithOptions(in nativeOptions, out var pointer, errorPointer, (uint)error.Length);
            var handle = new VideoDecoderHandle(pointer);
            try
            {
                NativeDecodeError.ThrowIfFailed(code, error, cancellationToken);
                if (handle.IsInvalid)
                {
                    throw new InvalidDataException("The native decoder did not return a valid handle.");
                }

                using var registration = cancellationToken.UnsafeRegister(static state => NativeDecodeMethods.Cancel((VideoDecoderHandle)state!), handle);
                code = NativeDecodeMethods.Open(handle, path, videoStreamIndex, errorPointer, (uint)error.Length);
                cancellationToken.ThrowIfCancellationRequested();
                NativeDecodeError.ThrowIfFailed(code, error, cancellationToken);
                NativeDecodeError.ThrowIfFailed(NativeDecodeMethods.GetTimeBase(handle, out var timeBase, errorPointer, (uint)error.Length), error, cancellationToken);
                return new(handle, new(timeBase.numerator, timeBase.denominator));
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
    }

    IVideoFrame? IVideoDecoder.ReadFrame(CancellationToken cancellationToken)
    {
        return ReadFrame(cancellationToken);
    }

    /// <summary>
    /// Move the keyframe corresponding to the source time forward and clear the decoding cache. The target value is rounded down according to the stream scale, without automatically resetting to zero.
    /// </summary>
    public unsafe void SeekToKeyFrame(MediaTime target, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var timestamp = target.ToTimestamp(StreamTimeBase, MediaTimeRounding.FLOOR).Value;
        if (timestamp == long.MinValue)
        {
            throw new ArgumentOutOfRangeException(nameof(target), "The seek time cannot use the undefined timestamp sentinel.");
        }

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);
            cancellationToken.ThrowIfCancellationRequested();
            using var registration = cancellationToken.UnsafeRegister(static state => NativeDecodeMethods.Cancel((VideoDecoderHandle)state!), handle);
            Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
            error.Clear();
            fixed (byte* errorPointer = error)
            {
                var code = NativeDecodeMethods.Seek(handle, timestamp, errorPointer, (uint)error.Length);
                cancellationToken.ThrowIfCancellationRequested();
                NativeDecodeError.ThrowIfFailed(code, error, cancellationToken);
                RefreshSessionInfo();
            }
        }
    }

    /// <summary>
    /// Obtain independent frames in sequence. Normally, EOF returns null. The estimated timestamp will not replace the original PTS.
    /// </summary>
    public DecodedVideoFrame? ReadFrame(CancellationToken cancellationToken = default)
    {
        return ReadFrameCore(null, cancellationToken);
    }

    internal DecodedVideoFrame? ReadFrameForSeek(MediaTime target, CancellationToken cancellationToken)
    {
        return ReadFrameCore(target, cancellationToken);
    }

    internal DecodedVideoFrame? ReadFrameForSeek(MediaTime target, ulong epoch, CancellationToken cancellationToken)
    {
        return ReadFrameCore(target, cancellationToken, epoch);
    }

    [SuppressMessage("ReSharper", "InconsistentlySynchronizedField", Justification = "Seek supersession bypasses the read lock; SafeHandle marshalling pins lifetime and the native method only updates an atomic epoch.")]
    internal void SetSeekEpoch(ulong epoch)
    {
        ObjectDisposedException.ThrowIf(handle.IsClosed, this);
        NativeDecodeMethods.SetSeekEpoch(handle, epoch);
    }

    private unsafe DecodedVideoFrame? ReadFrameCore(MediaTime? target, CancellationToken cancellationToken, ulong? seekEpoch = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);
            cancellationToken.ThrowIfCancellationRequested();
            using var registration = cancellationToken.UnsafeRegister(static state => NativeDecodeMethods.Cancel((VideoDecoderHandle)state!), handle);
            Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
            error.Clear();
            fixed (byte* errorPointer = error)
            {
                var code = target is { } selectedTime && seekEpoch is { } epoch
                    ? NativeDecodeMethods.ReadForSeekEpoch(handle, selectedTime.ToTimestamp(StreamTimeBase, MediaTimeRounding.FLOOR).Value,
                        epoch, out var pointer, errorPointer, (uint)error.Length)
                    : target is { } time && (NativeDecodeMethods.Features() & NativeDecodeMethods.SEEK_SELECTION_FEATURE) != 0
                    ? NativeDecodeMethods.ReadForSeek(handle, time.ToTimestamp(StreamTimeBase, MediaTimeRounding.FLOOR).Value,
                        out pointer, errorPointer, (uint)error.Length)
                    : NativeDecodeMethods.ReadNext(handle, out pointer, errorPointer, (uint)error.Length);
                var frameHandle = new DecodedFrameHandle(pointer);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    RefreshSessionInfo();
                    if (code == NativeDecodeMethods.EOF)
                    {
                        if (!frameHandle.IsInvalid)
                        {
                            throw new InvalidDataException("The native decoder returned a frame handle at EOF.");
                        }

                        frameHandle.Dispose();
                        return null;
                    }

                    NativeDecodeError.ThrowIfFailed(code, error, cancellationToken);
                    if (frameHandle.IsInvalid)
                    {
                        throw new InvalidDataException("The native decoder returned an empty frame.");
                    }

                    return new(frameHandle);
                }
                catch
                {
                    frameHandle.Dispose();
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// Any thread can request to terminate a session. This request does not release the currently used handles, and cannot be revoked.
    /// </summary>
    [SuppressMessage("ReSharper", "InconsistentlySynchronizedField", Justification = "Cancellation deliberately bypasses the read lock; SafeHandle marshalling pins lifetime and native cancellation only sets an atomic flag.")]
    public void Cancel()
    {
        ObjectDisposedException.ThrowIf(handle.IsClosed, this);
        NativeDecodeMethods.Cancel(handle);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (!handle.IsClosed)
            {
                NativeDecodeMethods.Cancel(handle);
            }
        }
        catch (ObjectDisposedException)
        {
        }

        lock (gate)
        {
            handle.Dispose();
        }
    }

    /// <summary>
    /// Query the number of active native decoders for lifecycle verification.
    /// </summary>
    public static uint GetLiveDecoderCount()
    {
        return NativeDecodeMethods.LiveDecoders();
    }

    /// <summary>
    /// Query the number of surviving native frames, used for lifecycle verification.
    /// </summary>
    public static uint GetLiveFrameCount()
    {
        return NativeDecodeMethods.LiveFrames();
    }

    internal static void RequireCore()
    {
        try
        {
            if ((NativeDecodeMethods.Features() & NativeDecodeMethods.CORE_FEATURE) == 0 ||
                NativeDecodeMethods.CoreVersion() != NativeDecodeMethods.CORE_VERSION ||
                (NativeDecodeMethods.CoreCapabilities() & NativeDecodeMethods.CORE_CAPABILITIES) != NativeDecodeMethods.CORE_CAPABILITIES)
            {
                throw new NotSupportedException("The native decoder library is missing the current shared media core; rebuild Decoder.");
            }
        }
        catch (EntryPointNotFoundException exception)
        {
            throw new NotSupportedException("The native decoder library is missing the shared media core version query; rebuild Decoder.", exception);
        }
    }

    private unsafe void RefreshSessionInfo()
    {
        var info = new NativeDecoderSessionInfo { structSize = (uint)sizeof(NativeDecoderSessionInfo), abiVersion = NativeDecodeMethods.ABI_VERSION };
        Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
        error.Clear();
        fixed (byte* errorPointer = error)
        {
            NativeDecodeError.ThrowIfFailed(NativeDecodeMethods.GetSessionInfo(handle, ref info, errorPointer, (uint)error.Length), error);
        }
        var value = new VideoDecodeSessionInfo((VideoDecodeMode)info.requestedMode, (VideoDecoderBackend)info.activeBackend,
            info.hardwareConfirmed != 0, NativeDecodeError.ReadText(new(info.fallbackReason, 256)), info.generation,
            info.deliveredFrames, info.decodeNanoseconds, info.downloadNanoseconds);
        Volatile.Write(ref sessionInfo, value);
    }

    private static Version ReadVersion(uint value)
    {
        return new(checked((int)(value >> 16)), checked((int)((value >> 8) & 255)), checked((int)(value & 255)));
    }

    private static void RequireSeekFeature()
    {
        try
        {
            const uint REQUIRED_FEATURES = NativeDecodeMethods.SEEK_FEATURE | NativeDecodeMethods.DISPLAY_TIMING_FEATURE |
                NativeDecodeMethods.SEEK_SUPERSESSION_FEATURE;
            if ((NativeDecodeMethods.Features() & REQUIRED_FEATURES) != REQUIRED_FEATURES)
            {
                throw new NotSupportedException("The native decoder library does not provide seeking, display timing, or recoverable seek interruption; rebuild Decoder.");
            }
        }
        catch (EntryPointNotFoundException exception)
        {
            throw new NotSupportedException("The native decoder library is missing the seeking capability query; rebuild Decoder.", exception);
        }
    }
}
