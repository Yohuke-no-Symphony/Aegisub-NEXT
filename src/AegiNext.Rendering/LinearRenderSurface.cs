using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace AegiNext.Rendering;

/// <summary>
/// Possesses a drawing context for the F16 surface outside the screen. The GPU context is held by the caller; instances are limited to using it within the same thread and current context.
/// </summary>
public sealed class LinearRenderSurface : IDisposable
{
    private readonly SKColorSpace colorSpace;
    private readonly SKSurface surface;
    private readonly GRContext? graphicsContext;
    private SKSurface? srgbReadback;
    private GpuLinearColorShader? extendedColorShader;
    private bool isDisposed;

    /// <summary>
    /// Creating a transparent black surface; no windows are created, nor do any display mappings or tone mapping operations take place.
    /// </summary>
    public LinearRenderSurface(RenderSurfaceInfo info, GRContext? graphicsContext = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        Info = info;
        this.graphicsContext = graphicsContext;
        colorSpace = SKColorSpace.CreateSrgbLinear();
        SKSurface? createdSurface = null;
        try
        {
            var imageInfo = new SKImageInfo(info.Width, info.Height, SKColorType.RgbaF16, SKAlphaType.Premul, colorSpace);
            createdSurface = (graphicsContext is null
                ? SKSurface.Create(imageInfo, info.RowBytes)
                : SKSurface.Create(graphicsContext, true, imageInfo))
                ?? throw new InvalidOperationException("The F16 offscreen surface could not be created.");
            createdSurface.Canvas.Clear(SKColors.Transparent);
            surface = createdSurface;
        }
        catch
        {
            createdSurface?.Dispose();
            colorSpace.Dispose();
            throw;
        }
    }

    public RenderSurfaceInfo Info { get; }

    internal SKCanvas Canvas
    {
        get
        {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            return surface.Canvas;
        }
    }

    internal SKColorSpace ColorSpace => colorSpace;

    internal SKImage Snapshot()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        return surface.Snapshot();
    }

    internal void ReplacePixels(ReadOnlySpan<Half> pixels)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        using var image = SKImage.FromPixelCopy(new(Info.Width, Info.Height, SKColorType.RgbaF16, SKAlphaType.Premul, colorSpace),
            MemoryMarshal.AsBytes(pixels), Info.RowBytes) ?? throw new InvalidOperationException("The F16 pixels could not be replaced.");
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        var saved = surface.Canvas.Save();
        try
        {
            surface.Canvas.ResetMatrix();
            surface.Canvas.DrawImage(image, 0, 0, paint);
        }
        finally
        {
            surface.Canvas.RestoreToCount(saved);
        }
    }

    /// <summary>Copies the closely arranged pre-multiplied sRGB BGRA pixels, preserving the transparency; the caller retains the returned buffer.</summary>
    public byte[] CopySrgbBgra()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        using var srgb = SKColorSpace.CreateSrgb();
        if (graphicsContext is not null)
        {
            return CopyGpuSrgbBgra(srgb);
        }
        using var bitmap = new SKBitmap(new SKImageInfo(Info.Width, Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, srgb));
        if (!surface.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
        {
            throw new InvalidOperationException("The sRGB preview pixels could not be read.");
        }

        var result = new byte[checked(Info.Width * Info.Height * 4)];
        for (var row = 0; row < Info.Height; row++)
        {
            Marshal.Copy(bitmap.GetPixels() + row * bitmap.RowBytes, result, row * Info.Width * 4, Info.Width * 4);
        }

        return result;
    }

    private unsafe byte[] CopyGpuSrgbBgra(SKColorSpace srgb)
    {
        var imageInfo = new SKImageInfo(Info.Width, Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, srgb);
        srgbReadback ??= SKSurface.Create(graphicsContext!, true, imageInfo)
            ?? throw new InvalidOperationException("The GPU sRGB readback surface could not be created.");
        using var image = surface.Snapshot();
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        srgbReadback.Canvas.DrawImage(image, 0, 0, paint);
        var result = new byte[checked(Info.Width * Info.Height * 4)];
        fixed (byte* pixels = result)
        {
            if (!srgbReadback.ReadPixels(imageInfo, (nint)pixels, Info.Width * 4, 0, 0))
            {
                throw new InvalidOperationException("The GPU sRGB preview pixels could not be read.");
            }
        }
        return result;
    }

    /// <summary>
    /// It has been set to transparent black, allowing for reuse in the next frame.
    /// </summary>
    public void Clear()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        surface.Canvas.Clear(SKColors.Transparent);
    }

    /// <summary>
    /// Fill the rectangle according to the pre-multiplied linear colors and the source-over rule. The coordinate unit is pixels.
    /// </summary>
    public void FillRectangle(Vector2 origin, Vector2 size, LinearColor color)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        var bounds = GetBounds(origin, size);
        using var paint = CreatePaint(color);
        surface.Canvas.DrawRect(bounds, paint);
    }

    /// <summary>
    /// Fill the ellipse within the specified boundary using grayscale anti-aliasing.
    /// </summary>
    public void FillEllipse(Vector2 origin, Vector2 size, LinearColor color)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        var bounds = GetBounds(origin, size);
        using var paint = CreatePaint(color);
        surface.Canvas.DrawOval(bounds, paint);
    }

    /// <summary>
    /// Draw the shaped text at the specified baseline origin; do not take over the ownership of the text resources.
    /// </summary>
    public void DrawText(ShapedTextRun text, Vector2 baselineOrigin, LinearColor color)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        ArgumentNullException.ThrowIfNull(text);
        RenderValidation.Point(baselineOrigin, nameof(baselineOrigin));
        using var paint = CreatePaint(color);
        surface.Canvas.DrawText(text.GetBlob(), baselineOrigin.X, baselineOrigin.Y, paint);
    }

    /// <summary>
    /// Create a snapshot of the source surface using source-over. The transparency applies to the entire layer, and both surfaces must use the same brightness scale.
    /// </summary>
    public void Composite(LinearRenderSurface source, Vector2 origin, float opacity)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(source.isDisposed, source);
        RenderValidation.Point(origin, nameof(origin));
        RenderValidation.UnitInterval(opacity, nameof(opacity));
        if (!source.Info.ReferenceWhiteNits.Equals(Info.ReferenceWhiteNits))
        {
            throw new ArgumentException("Reference-white luminance scales must match before composition.", nameof(source));
        }

        using var snapshot = source.surface.Snapshot();
        using var paint = CreatePaint(new(1, 1, 1, opacity));
        surface.Canvas.DrawImage(snapshot, origin.X, origin.Y, new SKSamplingOptions(SKFilterMode.Linear), paint);
    }

    /// <summary>
    /// Copy the original pre-multiplemented RGBA Half pixels row by row to the caller's buffer. The copies should be arranged vertically, without any need for further preprocessing or conversion to 8-bit format.
    /// </summary>
    public void CopyPixels(Span<Half> destination)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (destination.Length < Info.ChannelCount)
        {
            throw new ArgumentException("The destination buffer cannot contain all pixels.", nameof(destination));
        }

        using var pixels = surface.PeekPixels();
        if (pixels is null)
        {
            CopyGpuPixels(destination);
            return;
        }
        var bytes = pixels.GetPixelSpan();
        var rowChannels = Info.Width * 4;
        for (var row = 0; row < Info.Height; row++)
        {
            MemoryMarshal.Cast<byte, Half>(bytes.Slice(row * pixels.RowBytes, Info.RowBytes))
                .CopyTo(destination.Slice(row * rowChannels, rowChannels));
        }
    }

    private unsafe void CopyGpuPixels(Span<Half> destination)
    {
        fixed (Half* buffer = destination)
        {
            if (!surface.ReadPixels(new(Info.Width, Info.Height, SKColorType.RgbaF16, SKAlphaType.Premul, colorSpace),
                    (nint)buffer, Info.RowBytes, 0, 0))
            {
                throw new InvalidOperationException("The GPU offscreen pixels could not be read.");
            }
        }
    }

    /// <summary>
    /// Convert the F16 samples into closely packed pre-multiplied linear RGBA floats, preserving negative values and extended brightness levels. The caller has access to the target buffer.
    /// </summary>
    public unsafe void CopyPixels(Span<float> destination)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (destination.Length < Info.ChannelCount)
        {
            throw new ArgumentException("The destination buffer cannot contain all pixels.", nameof(destination));
        }

        var info = new SKImageInfo(Info.Width, Info.Height, SKColorType.RgbaF32, SKAlphaType.Premul, colorSpace);
        fixed (float* pixels = destination)
        {
            if (!surface.ReadPixels(info, (nint)pixels, checked(Info.Width * 4 * sizeof(float)), 0, 0))
            {
                throw new InvalidOperationException("The linear float pixels could not be read.");
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (isDisposed)
        {
            return;
        }

        srgbReadback?.Dispose();
        extendedColorShader?.Dispose();
        surface.Dispose();
        colorSpace.Dispose();
        isDisposed = true;
    }

    private SKPaint CreatePaint(LinearColor color)
    {
        var paint = new SKPaint();
        try
        {
            paint.IsAntialias = true;
            paint.BlendMode = SKBlendMode.SrcOver;
            paint.SetColor(new(color.Red, color.Green, color.Blue, color.Alpha), colorSpace);
            if (graphicsContext is not null && (color.Red is < 0 or > 1 || color.Green is < 0 or > 1 || color.Blue is < 0 or > 1))
            {
                extendedColorShader ??= new();
                extendedColorShader.Apply(paint, color.Red, color.Green, color.Blue, color.Alpha);
            }
            return paint;
        }
        catch
        {
            paint.Dispose();
            throw;
        }
    }

    private static SKRect GetBounds(Vector2 origin, Vector2 size)
    {
        RenderValidation.Point(origin, nameof(origin));
        RenderValidation.Point(size, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.X, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Y, nameof(size));
        var end = origin + size;
        RenderValidation.Point(end, nameof(size));
        return new(origin.X, origin.Y, end.X, end.Y);
    }
}
