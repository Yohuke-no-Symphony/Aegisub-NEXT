using System.Buffers.Binary;
using System.Collections.Immutable;
using AegiNext.Core.Timing;
using SkiaSharp;

namespace AegiNext.Rendering.Images;

/// <summary>Use SKCodec for unified decoding of PNG, JPEG, BMP, and GIF; APNG that are not supported should be rejected.</summary>
public sealed class SkiaImageDecoder : IImageDecoder
{
    /// <inheritdoc />
    public ImageMetadata Probe(Stream stream)
    {
        using var session = Open(stream);
        return session.Metadata;
    }

    /// <inheritdoc />
    public SKImage DecodeFrame(Stream stream, int frameIndex)
    {
        using var session = Open(stream);
        return session.DecodeFrame(frameIndex);
    }

    /// <inheritdoc />
    public SKImage CreateThumbnail(Stream stream, int maximumDimension)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumDimension);
        using var session = Open(stream);
        using var frame = session.DecodeFrame(0);
        var scale = Math.Min(1, (double)maximumDimension / Math.Max(frame.Width, frame.Height));
        var width = Math.Max(1, (int)Math.Round(frame.Width * scale));
        var height = Math.Max(1, (int)Math.Round(frame.Height * scale));
        using var colorSpace = SKColorSpace.CreateSrgb();
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, colorSpace))
            ?? throw new InvalidOperationException("The image thumbnail could not be created.");
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(frame, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
        return surface.Snapshot();
    }

    internal static ImageDecodeSession Open(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var data = ReadBounded(stream);
        SKCodec? codec = null;
        try
        {
            RejectAnimatedPng(data.AsSpan());
            codec = SKCodec.Create(data) ?? throw new InvalidDataException("The image content could not be recognized.");
            if (codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or
                SKEncodedImageFormat.Bmp or SKEncodedImageFormat.Gif or SKEncodedImageFormat.Webp))
            {
                throw new InvalidDataException("Only PNG, JPEG, BMP, GIF, and WebP images are supported.");
            }

            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > ImageDecodeLimits.MaximumPixels)
            {
                throw new InvalidDataException("The image exceeds the pixel budget.");
            }

            var count = Math.Max(1, codec.FrameCount);
            if (count > ImageDecodeLimits.MaximumFrameCount)
            {
                throw new InvalidDataException("The image frame count exceeds the decoding budget.");
            }

            var frames = codec.FrameInfo;
            var durations = ImmutableArray.CreateBuilder<MediaTime>(count);
            for (var index = 0; index < count; index++)
            {
                var milliseconds = index < frames.Length ? frames[index].Duration : 0;
                durations.Add(count == 1 ? MediaTime.Zero : new(milliseconds > 0 ? milliseconds : 100, 1000));
            }

            return new(data, codec, new(info.Width, info.Height, durations.MoveToImmutable(), codec.RepetitionCount));
        }
        catch
        {
            codec?.Dispose();
            data.Dispose();
            throw;
        }
    }

    private static SKData ReadBounded(Stream stream)
    {
        if (stream.CanSeek)
        {
            var length = stream.Length - stream.Position;
            if (length <= 0 || length > ImageDecodeLimits.MaximumEncodedBytes)
            {
                throw new InvalidDataException("The image file is empty or exceeds 256 MiB.");
            }

            return SKData.Create(stream) ?? throw new InvalidDataException("The image content could not be read.");
        }

        using var buffer = new MemoryStream();
        var bytes = new byte[81920];
        int count;
        while ((count = stream.Read(bytes)) != 0)
        {
            if (buffer.Length + count > ImageDecodeLimits.MaximumEncodedBytes)
            {
                throw new InvalidDataException("The image file exceeds 256 MiB.");
            }
            buffer.Write(bytes, 0, count);
        }

        if (buffer.Length == 0)
        {
            throw new InvalidDataException("The image file is empty.");
        }
        return SKData.CreateCopy(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)));
    }

    private static void RejectAnimatedPng(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (!bytes.StartsWith(signature))
        {
            return;
        }

        var offset = signature.Length;
        while (offset <= bytes.Length - 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(offset, 4));
            if (length > bytes.Length - offset - 12)
            {
                throw new InvalidDataException("The PNG chunk length is invalid.");
            }
            var kind = bytes.Slice(offset + 4, 4);
            if (kind.SequenceEqual("acTL"u8))
            {
                throw new NotSupportedException("Animated APNG images are not supported; use GIF or animated WebP.");
            }
            if (kind.SequenceEqual("IEND"u8))
            {
                break;
            }
            offset = checked(offset + (int)length + 12);
        }
    }
}
