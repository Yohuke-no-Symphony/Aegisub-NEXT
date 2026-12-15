using System.Collections.Immutable;
using System.Diagnostics;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Rendering.Images;

namespace AegiNext.Rendering.Projects;

public sealed partial class ProjectSceneRenderer
{
    private LinearRenderSurface? frameSurface;
    private ImmutableArray<EvaluatedLayer> frameLayers = [];
    private ImmutableArray<ImageFrameIdentity?> frameImageFrames = [];
    private bool frameValid;
    private ulong frameRevision;
    private ulong frameEvaluations;
    private ulong frameRedraws;
    private ulong frameCopies;
    private ulong frameCopiedBytes;
    private double frameEvaluateMilliseconds;
    private double frameDrawMilliseconds;
    private double frameCopyMilliseconds;
    private readonly bool profileFrameCache = Environment.GetEnvironmentVariable("AEGINEXT_EXPORT_PROFILE") == "1";

    /// <summary>Returns the counts of accumulated evaluations, redraws, and pixel copies; phase time is only collected when export performance diagnostics are enabled.</summary>
    public ProjectFrameCacheStatistics FrameCacheStatistics => new(frameEvaluations, frameRedraws, frameCopies,
        frameCopiedBytes, frameEvaluateMilliseconds, frameDrawMilliseconds, frameCopyMilliseconds);

    /// <summary>
    /// Reuse the full-size F16 frames owned by the renderer, and always fully copy the pre-multiplied linear float pixels. Determine whether to redraw this process again.
    /// </summary>
    public bool CopyCachedFramePixels(ProjectDocument document, MediaTime time, Span<float> destination,
        CancellationToken cancellationToken = default)
    {
        UpdateFramePixels(document, time, destination, 0, true, cancellationToken, out var redrawn);
        return redrawn;
    }

    /// <summary>
    /// Only writes pixels when the foreground changes or the target does not hold the current version. No writing is performed for empty foregrounds.
    /// The caller must retain the target content and only record the returned version after successful execution. When the target is replaced or becomes invalid, zero should be passed as the value to be used.
    /// </summary>
    public CachedFramePixelUpdate UpdateCachedFramePixels(ProjectDocument document, MediaTime time,
        Span<float> destination, ulong destinationRevision, CancellationToken cancellationToken = default)
    {
        return UpdateFramePixels(document, time, destination, destinationRevision, false, cancellationToken, out _);
    }

    private CachedFramePixelUpdate UpdateFramePixels(ProjectDocument document, MediaTime time, Span<float> destination,
        ulong destinationRevision, bool alwaysCopy, CancellationToken cancellationToken, out bool redrawn)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        ArgumentNullException.ThrowIfNull(document);
        if (destination.Length < checked(document.Width * document.Height * 4))
        {
            throw new ArgumentException("The destination buffer cannot contain all pixels.", nameof(destination));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Prepare(document);
        var start = profileFrameCache ? Stopwatch.GetTimestamp() : 0;
        var layers = SceneEvaluator.Evaluate(prepared!, time);
        frameEvaluations++;
        if (profileFrameCache)
        {
            frameEvaluateMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        var imageFrames = ImageFrames(document, layers, time);
        redrawn = !frameValid || !Equivalent(frameLayers, layers) || !frameImageFrames.SequenceEqual(imageFrames);
        if (redrawn)
        {
            frameValid = false;
            start = profileFrameCache ? Stopwatch.GetTimestamp() : 0;
            if (!layers.IsEmpty)
            {
                frameSurface ??= new(new(document.Width, document.Height, (float)document.ReferenceWhiteNits), graphicsContext);
                frameSurface.Clear();
                foreach (var layer in layers)
                {
                    DrawLayer(document, frameSurface.Canvas, layer, time, cancellationToken: cancellationToken);
                }
            }

            frameRedraws++;
            if (profileFrameCache)
            {
                frameDrawMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var updated = redrawn || destinationRevision != frameRevision;
        if (alwaysCopy || (updated && !layers.IsEmpty))
        {
            start = profileFrameCache ? Stopwatch.GetTimestamp() : 0;
            if (layers.IsEmpty)
            {
                destination[..checked(document.Width * document.Height * 4)].Clear();
            }
            else
            {
                frameSurface!.CopyPixels(destination);
            }

            frameCopies++;
            frameCopiedBytes += checked((ulong)document.Width * (ulong)document.Height * 4 * sizeof(float));
            if (profileFrameCache)
            {
                frameCopyMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (redrawn)
        {
            frameRevision = checked(frameRevision + 1);
            frameLayers = layers;
            frameImageFrames = imageFrames;
            frameValid = true;
        }

        return new(frameRevision, updated, layers.IsEmpty);
    }

    private void ClearFrameCache()
    {
        frameSurface?.Dispose();
        frameSurface = null;
        frameLayers = [];
        frameImageFrames = [];
        frameValid = false;
    }
}
