using System.Collections.Immutable;
using AegiNext.Core.Media;
using AegiNext.Core.Timing;

namespace AegiNext.Media.Decoding;

/// <summary>
/// A factual snapshot of the actual decoding or hardware download of frames; the color information at the frame level is not supplemented by stream-level information. The estimated timestamp is saved separately from the original PTS.
/// The backends CPU and GPU may deliver different pixel layouts, encoding sizes, and trim rectangles. The visible area is defined as the size minus the trim.
/// The backend will not create any encoding data that has been removed by the hardware. Instead, the hardware will retain the actual plane, color depth, and transparency information.
/// </summary>
public sealed record VideoFrameInfo
{
    internal unsafe VideoFrameInfo(NativeDecodedFrameInfo value, NativeDecodedHdrInfo hdr, ImmutableArray<string> sideDataTypes,
        NativeFrameDisplayTiming? displayTiming = null)
    {
        if (value.width == 0 || value.height == 0 || value.planeCount is 0 or > 4 || value.componentCount is 0 or > 4)
        {
            throw new InvalidDataException("The native video frame dimensions, plane count, or component count are invalid.");
        }

        Width = checked((int)value.width);
        Height = checked((int)value.height);
        PlaneCount = checked((int)value.planeCount);
        PixelFormatId = value.pixelFormat;
        PixelFormat = NativeDecodeError.ReadText(new(value.pixelFormatName, NativeDecodeMethods.NAME_CAPACITY));
        TimeBase = ReadTimeBase(value.timeBaseNum, value.timeBaseDen);
        RawFrameTimeBase = ReadTimeBase(value.rawFrameTimeBaseNum, value.rawFrameTimeBaseDen);
        StreamTimeBase = ReadTimeBase(value.streamTimeBaseNum, value.streamTimeBaseDen);
        RawFrameTimeBaseNumerator = value.rawFrameTimeBaseNum;
        RawFrameTimeBaseDenominator = value.rawFrameTimeBaseDen;
        PresentationTimestampValue = ReadTimestampValue(value.pts, (value.flags & 1) != 0);
        BestEffortTimestampValue = ReadTimestampValue(value.bestEffortTimestamp, (value.flags & 2) != 0);
        PresentationTimestamp = PresentationTimestampValue is { } pts && TimeBase is { } timeBase ? new(pts, timeBase) : null;
        BestEffortTimestamp = BestEffortTimestampValue is { } estimate && StreamTimeBase is { } streamBase ? new(estimate, streamBase) : null;
        DisplayTiming = displayTiming is { } timing ? ReadDisplayTiming(timing) :
            PresentationTimestamp is { } original ? new(original, VideoDisplayTimingEvidence.OriginalPts) :
            BestEffortTimestamp is { } bestEffort ? new(bestEffort, VideoDisplayTimingEvidence.BestEffortTimestamp) : null;
        if (DisplayTiming is { IsDerived: false } direct && direct.Timestamp !=
            (direct.Evidence == VideoDisplayTimingEvidence.OriginalPts ? PresentationTimestamp : BestEffortTimestamp))
        {
            throw new InvalidDataException("The direct display time of native video frames does not match the original time.");
        }
        DurationTicks = (value.flags & 4) != 0 && value.duration > 0 ? value.duration : null;
        IsKeyFrame = (value.flags & 8) != 0;
        IsCorrupt = (value.flags & 16) != 0;
        IsInterlaced = (value.flags & 32) != 0;
        IsTopFieldFirst = (value.flags & 64) != 0;
        DecodeErrorFlags = value.decodeErrorFlags;
        SampleAspectRatio = value.sampleAspectRatioNum > 0 && value.sampleAspectRatioDen > 0
            ? new(value.sampleAspectRatioNum, value.sampleAspectRatioDen)
            : null;
        CropLeft = checked((int)value.cropLeft);
        CropTop = checked((int)value.cropTop);
        CropRight = checked((int)value.cropRight);
        CropBottom = checked((int)value.cropBottom);
        if ((long)CropLeft + CropRight >= Width || (long)CropTop + CropBottom >= Height)
        {
            throw new InvalidDataException("The native video frame crop exceeds the frame dimensions.");
        }

        var depths = ImmutableArray.CreateBuilder<int>(checked((int)value.componentCount));
        for (var index = 0; index < value.componentCount; index++)
        {
            depths.Add(checked((int)value.componentDepth[index]));
        }

        ComponentDepths = depths.ToImmutable();
        Color = new()
        {
            Range = ReadOptionalName(value.colorRangeName),
            Matrix = ReadOptionalName(value.colorMatrixName),
            Primaries = ReadOptionalName(value.colorPrimariesName),
            Transfer = ReadOptionalName(value.colorTransferName),
            ChromaLocation = ReadOptionalName(value.chromaLocationName)
        };
        ColorRangeCode = value.colorRange;
        ColorMatrixCode = value.colorMatrix;
        ColorPrimariesCode = value.colorPrimaries;
        ColorTransferCode = value.colorTransfer;
        ChromaLocationCode = value.chromaLocation;
        AlphaModeCode = value.alphaMode;
        AlphaMode = ReadOptionalName(value.alphaModeName);
        SideDataTypes = sideDataTypes;
        MasteringDisplay = ReadMastering(hdr);
        ContentLight = (hdr.flags & 8) != 0 ? new()
        {
            MaxContentLightLevel = hdr.maxContentLightLevel == 0 ? null : hdr.maxContentLightLevel,
            MaxFrameAverageLightLevel = hdr.maxFrameAverageLightLevel == 0 ? null : hdr.maxFrameAverageLightLevel
        } : null;
    }

    public int Width { get; }

    public int Height { get; }

    public int PlaneCount { get; }

    public string PixelFormat { get; }

    public int PixelFormatId { get; }

    public MediaTimeBase? TimeBase { get; }

    public MediaTimeBase? RawFrameTimeBase { get; }

    public MediaTimeBase? StreamTimeBase { get; }

    public int RawFrameTimeBaseNumerator { get; }

    public int RawFrameTimeBaseDenominator { get; }

    public long? PresentationTimestampValue { get; }

    public long? BestEffortTimestampValue { get; }

    public MediaTimestamp? PresentationTimestamp { get; }

    public MediaTimestamp? BestEffortTimestamp { get; }

    /// <summary>The independent display time that can be used for navigation; this includes both the actual time and the clearly documented reasons for its calculation.</summary>
    public VideoFrameDisplayTiming? DisplayTiming { get; }

    public long? DurationTicks { get; }

    public bool IsKeyFrame { get; }

    public bool IsCorrupt { get; }

    public bool IsInterlaced { get; }

    public bool IsTopFieldFirst { get; }

    public uint DecodeErrorFlags { get; }

    public MediaRatio? SampleAspectRatio { get; }

    public int CropLeft { get; }

    public int CropTop { get; }

    public int CropRight { get; }

    public int CropBottom { get; }

    public ImmutableArray<int> ComponentDepths { get; }

    public MediaColorInfo Color { get; }

    public int ColorRangeCode { get; }

    public int ColorMatrixCode { get; }

    public int ColorPrimariesCode { get; }

    public int ColorTransferCode { get; }

    public int ChromaLocationCode { get; }

    public int AlphaModeCode { get; }

    public string? AlphaMode { get; }

    public MediaMasteringDisplayInfo? MasteringDisplay { get; }

    public MediaContentLightInfo? ContentLight { get; }

    public ImmutableArray<string> SideDataTypes { get; }

    private static MediaTimeBase? ReadTimeBase(int numerator, int denominator)
    {
        return numerator > 0 && denominator > 0 ? new(numerator, denominator) : null;
    }

    private static VideoFrameDisplayTiming? ReadDisplayTiming(NativeFrameDisplayTiming value)
    {
        if (value.evidence == 0)
        {
            return null;
        }

        if (value.reserved != 0 || (value.evidence & ~31u) != 0 ||
            (value.evidence & 19u) is not (1u or 2u or 16u) || value.timestamp == long.MinValue ||
            ReadTimeBase(value.timeBaseNum, value.timeBaseDen) is not { } timeBase)
        {
            throw new InvalidDataException("The display time of the native video frame or the basis for its derivation is invalid.");
        }

        return new(new(value.timestamp, timeBase), (VideoDisplayTimingEvidence)value.evidence);
    }

    private static long? ReadTimestampValue(long value, bool present)
    {
        if (present && value == long.MinValue)
        {
            throw new InvalidDataException("The native frame marks an undefined timestamp as known.");
        }

        return present ? value : null;
    }

    private static unsafe string? ReadOptionalName(byte* name)
    {
        var text = NativeDecodeError.ReadText(new(name, NativeDecodeMethods.NAME_CAPACITY));
        return text.Length > 0 ? text : null;
    }

    private static MediaMasteringDisplayInfo? ReadMastering(NativeDecodedHdrInfo value)
    {
        if ((value.flags & 1) == 0)
        {
            return null;
        }

        var primariesPresent = (value.flags & 2) != 0;
        var luminancePresent = (value.flags & 4) != 0;
        return new()
        {
            RedX = primariesPresent ? ReadRatio(value.redX) : null,
            RedY = primariesPresent ? ReadRatio(value.redY) : null,
            GreenX = primariesPresent ? ReadRatio(value.greenX) : null,
            GreenY = primariesPresent ? ReadRatio(value.greenY) : null,
            BlueX = primariesPresent ? ReadRatio(value.blueX) : null,
            BlueY = primariesPresent ? ReadRatio(value.blueY) : null,
            WhitePointX = primariesPresent ? ReadRatio(value.whitePointX) : null,
            WhitePointY = primariesPresent ? ReadRatio(value.whitePointY) : null,
            MinLuminance = luminancePresent ? ReadRatio(value.minLuminance) : null,
            MaxLuminance = luminancePresent ? ReadRatio(value.maxLuminance) : null
        };
    }

    private static MediaRatio? ReadRatio(NativeDecodeRatio value)
    {
        if (value.numerator == 0 && value.denominator == 0)
        {
            return null;
        }

        if (value.denominator <= 0)
        {
            throw new InvalidDataException("The rational denominator of native HDR metadata is invalid.");
        }

        return new(value.numerator, value.denominator);
    }
}
