using AegiNext.Core.Projects;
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
    private PlaybackCanvasFrame? lastPresented;
    private SdrVideoFrame? lastFrame;
    private SKImage? videoImage;
    private SystemFontCatalog? fonts;
    private string? directory;
    private GRContext? failedContext;
    private ProjectDocument? failedDocument;
    private bool? available;
    private bool disposed;

    internal PlaybackCanvasFrame? FindPresentation(PlaybackCanvasFrame input)
    {
        var previous = Volatile.Read(ref lastPresented);
        return previous is not null && input.PauseHandoff?.SharesPresentationWith(previous.PauseHandoff) == true &&
            ReferenceEquals(previous.Document, input.Document) &&
            previous.Directory == input.Directory && ReferenceEquals(previous.Fonts, input.Fonts) ? previous : null;
    }

    internal void ReleasePresentation(PlaybackPauseHandoff handoff)
    {
        if (Volatile.Read(ref lastPresented) is { } previous && handoff.SharesPresentationWith(previous.PauseHandoff))
        {
            Interlocked.CompareExchange(ref lastPresented, null, previous);
        }
    }

    internal void Render(ImmediateDrawingContext context, Rect bounds, PlaybackCanvasFrame input,
        Action<SdrVideoFrame, string>? drawn, CancellationToken playbackLifetime)
    {
        lock (gate)
        {
            if (disposed || playbackLifetime.IsCancellationRequested && input.PauseHandoff?.IsHolding != true)
            {
                return;
            }
            var document = input.Document;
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
                var destination = new SKRect((float)bounds.X, (float)bounds.Y, (float)bounds.Right, (float)bounds.Bottom);
                var opacity = (byte)Math.Clamp(Math.Round(lease!.CurrentOpacity * 255), 0, 255);
                if (DrawFrame(lease.SkCanvas, graphics, destination, opacity, input, playbackLifetime) is { } frame)
                {
                    drawn?.Invoke(frame, "gpu");
                }
                failedDocument = null;
                failedContext = null;
                SetAvailable(true);
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or IOException or InvalidDataException or ArgumentException
                or PlatformGraphicsContextLostException or Avalonia.OpenGL.OpenGlException)
            {
                System.Diagnostics.Trace.TraceWarning("Window video preview failed: {0}", error.Message);
                if (error is IOException or InvalidDataException or ArgumentException)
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

    internal SdrVideoFrame? DrawFrame(SKCanvas canvas, GRContext? graphics, SKRect destination, byte opacity,
        PlaybackCanvasFrame input, CancellationToken lifetime)
    {
        if (!lifetime.IsCancellationRequested && input.Background is { } frame)
        {
            try
            {
                DrawScene(canvas, graphics, destination, opacity, input, frame, lifetime);
                var previousFrame = Interlocked.Exchange(ref lastPresented, input);
                if (!ReferenceEquals(previousFrame?.PauseHandoff, input.PauseHandoff))
                {
                    previousFrame?.PauseHandoff?.End();
                }
                return frame;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
        }

        if (input.PauseHandoff?.IsHolding != true || FindPresentation(input) is not { Background: { } background } previous)
        {
            return null;
        }

        DrawScene(canvas, graphics, destination, opacity, previous, background, CancellationToken.None);
        return background;
    }

    private void DrawScene(SKCanvas canvas, GRContext? graphics, SKRect destination, byte opacity,
        PlaybackCanvasFrame input, SdrVideoFrame frame, CancellationToken lifetime)
    {
        if (renderer is null || directory != input.Directory || !ReferenceEquals(fonts, input.Fonts))
        {
            var next = new ProjectSceneRenderer(new DirectoryProjectAssetResolver(input.Directory), input.Fonts,
                skipUnavailableImagesInPreview: true);
            renderer?.Dispose();
            renderer = next;
            directory = input.Directory;
            fonts = input.Fonts;
        }
        if (!ReferenceEquals(lastFrame, frame))
        {
            var next = WrapPixels(frame);
            videoImage?.Dispose();
            videoImage = next;
            lastFrame = frame;
        }
        var size = ProjectPreviewConverter.GetPreviewSize(input.Document, frame.Width, frame.Height);
        renderer.DrawCanvasPreview(input.Document, input.Time, videoImage!, size.Width, size.Height,
            canvas, destination, graphics, opacity, lifetime);
        if (renderer.PreviewImageFailures.Count > 0)
        {
            throw renderer.PreviewImageFailures.Values.First();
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
        if (!value)
        {
            Volatile.Write(ref lastPresented, null);
        }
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
            Volatile.Write(ref lastPresented, null);
            failedContext = null;
            failedDocument = null;
        }
    }
}
