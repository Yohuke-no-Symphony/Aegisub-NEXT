using System.Diagnostics;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Rendering;
using AegiNext.Media.Preview;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;

namespace AegiNext.Desktop.Controls;

public sealed partial class EffectCanvasControl
{
    private PlaybackCanvasPresenter? playbackPresenter;
    private SdrVideoFrame? displayedSourceFrame;
    private bool compositeOnCanvas;
    private CancellationToken playbackPresentationLifetime;
    private long lastPlaybackProbe;

    internal bool CanComposePlaybackOnCanvas { get; private set; }
    internal event EventHandler? RealtimePreviewAvailabilityChanged;
    internal Action<SdrVideoFrame, string>? FrameDrawn { get; set; }

    private void DrawScenePresentation(DrawingContext context, Rect board, ProjectDocument sceneDocument)
    {
        if (CanComposePlaybackOnCanvas && compositeFrame is { } frame && TryGetCanvasPlaybackTime(sceneDocument, out var evaluated))
        {
            context.Custom(new PlaybackCanvasDrawOperation(playbackPresenter!, board, sceneDocument,
                evaluated, frame, directory, fontCatalog, FrameDrawn, playbackPresentationLifetime));
            if (!ReferenceEquals(renderedVideo, frame))
            {
                renderedVideo = frame;
                presentedPreviewSequence = ++previewSequence;
            }
            return;
        }

        PresentScene(sceneDocument);
        if (sceneSurface.Bitmap is { } bitmap)
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), board);
            if (FrameDrawn is { } drawn && displayedSourceFrame is { } presented)
            {
                context.Custom(new PlaybackFrameDrawMarker(board, presented, drawn));
            }
        }
        if (!CanComposePlaybackOnCanvas && video is not null &&
            (lastPlaybackProbe == 0 || Stopwatch.GetElapsedTime(lastPlaybackProbe) >= TimeSpan.FromSeconds(2)))
        {
            lastPlaybackProbe = Stopwatch.GetTimestamp();
            playbackPresenter ??= new(OnPlaybackAvailabilityChanged);
            context.Custom(new PlaybackCanvasDrawOperation(playbackPresenter, board, sceneDocument, default, null, directory, null, null));
        }
    }

    internal bool TryGetCanvasPlaybackTime(ProjectDocument sceneDocument, out MediaTime evaluationTime)
    {
        evaluationTime = compositeTime.GetValueOrDefault();
        if (!compositeOnCanvas || !playbackActive || interactivePreview || HasActiveDrag ||
            compositeTime is null || playbackPresentationLifetime.IsCancellationRequested || !MatchesCompositeScene(sceneDocument))
        {
            return false;
        }
        return playbackPresentationLifetime.CanBeCanceled || CanReuseComposite(sceneDocument);
    }

    private void PresentSceneSurface(SdrVideoFrame pixels, SdrVideoFrame? source)
    {
        sceneSurface.Present(pixels);
        displayedSourceFrame = source;
    }

    private void OnPlaybackAvailabilityChanged(PlaybackCanvasPresenter sender, bool available)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!disposed && ReferenceEquals(playbackPresenter, sender) && CanComposePlaybackOnCanvas != available)
            {
                CanComposePlaybackOnCanvas = available;
                renderedDocument = null;
                renderedVideo = null;
                RealtimePreviewAvailabilityChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
        }, DispatcherPriority.Render);
    }

    private void ResetPlaybackPresenter()
    {
        playbackPresenter?.Dispose();
        playbackPresenter = null;
        lastPlaybackProbe = 0;
        if (CanComposePlaybackOnCanvas)
        {
            CanComposePlaybackOnCanvas = false;
            RealtimePreviewAvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
