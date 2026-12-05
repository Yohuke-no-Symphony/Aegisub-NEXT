using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Media.Preview;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.Projects;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Skia;
using SkiaSharp;

namespace AegiNext.Desktop.Rendering;

internal sealed class PlaybackCanvasPresenter(Action<PlaybackCanvasPresenter, bool> availabilityChanged) : IDisposable
{
    private readonly Lock gate = new();
    private ProjectSceneRenderer? renderer;
    private SdrVideoFrame? lastFrame;
    private SKImage? videoImage;
    private SystemFontCatalog? fonts;
    private string? directory;
    private GRContext? failedContext;
    private ProjectDocument? failedDocument;
    private bool? available;
    private bool disposed;

    internal void Render(ImmediateDrawingContext context, Rect bounds, ProjectDocument? document, MediaTime time,
        SdrVideoFrame? frame, string assetDirectory, SystemFontCatalog? fontCatalog, Action<SdrVideoFrame, string>? drawn,
        CancellationToken playbackLifetime)
    {
        lock (gate)
        {
            if (disposed || playbackLifetime.IsCancellationRequested)
            {
                return;
            }
            GRContext? graphics = null;
            try
            {
                using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
                graphics = lease?.GrContext;
                if (graphics is null || graphics.IsAbandoned || ReferenceEquals(failedContext, graphics) ||
                    failedDocument is not null && ReferenceEquals(failedDocument, document))
                {
                    SetAvailable(false);
                    return;
                }
                if (frame is not null && document is not null)
                {
                    if (renderer is null || directory != assetDirectory || !ReferenceEquals(fonts, fontCatalog))
                    {
                        var next = new ProjectSceneRenderer(new DirectoryProjectAssetResolver(assetDirectory), fontCatalog,
                            skipUnavailableImagesInPreview: true);
                        renderer?.Dispose();
                        renderer = next;
                        directory = assetDirectory;
                        fonts = fontCatalog;
                    }
                    if (!ReferenceEquals(lastFrame, frame))
                    {
                        var next = WrapPixels(frame);
                        videoImage?.Dispose();
                        videoImage = next;
                        lastFrame = frame;
                    }
                    var size = ProjectPreviewConverter.GetPreviewSize(document, frame.Width, frame.Height);
                    var destination = new SKRect((float)bounds.X, (float)bounds.Y, (float)bounds.Right, (float)bounds.Bottom);
                    renderer.DrawCanvasPreview(document, time, videoImage!, size.Width, size.Height, lease!.SkCanvas, destination,
                        graphics, (byte)Math.Clamp(Math.Round(lease.CurrentOpacity * 255), 0, 255), playbackLifetime);
                    if (renderer.PreviewImageFailures.Count > 0)
                    {
                        throw renderer.PreviewImageFailures.Values.First();
                    }
                    drawn?.Invoke(frame, "gpu");
                }
                failedDocument = null;
                failedContext = null;
                SetAvailable(true);
            }
            catch (OperationCanceledException) when (playbackLifetime.IsCancellationRequested)
            {
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or IOException or InvalidDataException or ArgumentException
                or PlatformGraphicsContextLostException or Avalonia.OpenGL.OpenGlException)
            {
                System.Diagnostics.Trace.TraceWarning("Window video preview failed: {0}", error.Message);
                if (document is not null && error is IOException or InvalidDataException or ArgumentException)
                {
                    failedDocument = document;
                }
                else
                {
                    failedContext = graphics;
                }
                SetAvailable(false);
            }
        }
    }

    private static unsafe SKImage WrapPixels(SdrVideoFrame frame)
    {
        using var srgb = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque, srgb);
        var pin = frame.Pixels.Pin();
        IDisposable? owner = pin;
        void ReleasePin() => Interlocked.Exchange(ref owner, null)?.Dispose();
        SKData data;
        try
        {
            data = SKData.Create((nint)pin.Pointer, frame.Pixels.Length, (_, _) => ReleasePin())
                ?? throw new InvalidOperationException("The preview background could not be shared.");
        }
        catch
        {
            ReleasePin();
            throw;
        }
        using (data)
        {
            return SKImage.FromPixels(info, data, frame.Width * 4)
                ?? throw new InvalidOperationException("The preview background could not be wrapped.");
        }
    }

    private void SetAvailable(bool value)
    {
        if (available != value)
        {
            available = value;
            availabilityChanged(this, value);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            renderer?.Dispose();
            renderer = null;
            videoImage?.Dispose();
            videoImage = null;
            lastFrame = null;
            failedContext = null;
            failedDocument = null;
        }
    }
}
