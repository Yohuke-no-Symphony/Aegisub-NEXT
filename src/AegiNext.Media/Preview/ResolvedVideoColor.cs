using AegiNext.Media.Decoding;

namespace AegiNext.Media.Preview;

/// <summary>The effective colors derived from the shared native media core remain unchanged; the original frame details remain intact.</summary>
public sealed record ResolvedVideoColor
{
    private ResolvedVideoColor(NativeResolvedColor color)
    {
        Range = color.range;
        Matrix = color.matrix;
        Primaries = color.primaries;
        Transfer = color.transfer;
        ChromaLocation = color.chromaLocation;
        AlphaMode = color.alphaMode;
        InferredFields = color.inferredFields;
    }

    public int Range { get; }

    public int Matrix { get; }

    public int Primaries { get; }

    public int Transfer { get; }

    public int ChromaLocation { get; }

    public int AlphaMode { get; }

    /// <summary>Missing field inference bits: Range 1, Matrix 2, Base Color 4, Transfer Function 8, Chromatic Position 16.</summary>
    public uint InferredFields { get; }

    /// <summary>Parse valid colors on frames with native references, and retain the HDR evidence constraints at the stream level.</summary>
    public static ResolvedVideoColor Resolve(IVideoFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return frame switch
        {
            DecodedVideoFrame decoded => decoded.UseHandle(ResolveHandle),
            VideoFrameLease lease => lease.UseHandle(ResolveHandle),
            _ => throw new NotSupportedException("Color analysis requires the use of decoded frames with native references.")
        };
    }

    internal static unsafe ResolvedVideoColor ResolveHandle(DecodedFrameHandle frame)
    {
        FfmpegVideoDecoder.RequireCore();
        var color = new NativeResolvedColor
        {
            structSize = (uint)sizeof(NativeResolvedColor), abiVersion = NativeDecodeMethods.ABI_VERSION
        };
        Span<byte> error = stackalloc byte[NativeDecodeMethods.ERROR_CAPACITY];
        error.Clear();
        fixed (byte* errorPointer = error)
        {
            NativeDecodeError.ThrowIfFailed(NativeDecodeMethods.ResolveColor(frame, ref color, errorPointer, (uint)error.Length), error);
        }
        if (color.coreVersion != NativeDecodeMethods.CORE_VERSION)
        {
            throw new NotSupportedException("The core version of the native color parsing does not match.");
        }
        return new(color);
    }
}
