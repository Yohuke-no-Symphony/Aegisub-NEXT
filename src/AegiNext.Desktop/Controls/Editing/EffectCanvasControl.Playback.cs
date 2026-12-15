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
    private PlaybackPauseHandoff? playbackHandoff;
    private PlaybackPauseHandoff? retiringHandoff;
    private bool WaitingForPauseFrame => playbackHandoff?.IsHolding == true && playbackPresentationLifetime.CanBeCanceled;
    private long lastPlaybackProbe;

    internal bool CanComposePlaybackOnCanvas { get; private set; }
    internal event EventHandler? RealtimePreviewAvailabilityChanged;
    internal Action<SdrVideoFrame, string>? FrameDrawn { get; set; }

    private void DrawScenePresentation(DrawingContext context, Rect board, ProjectDocument sceneDocument)
    {
        if (playbackHandoff is { IsHolding: true } active && (!MatchesCompositeScene(sceneDocument) || HasActiveDrag))
        {
            active.End();
            playbackPresenter?.ReleasePresentation(active);
            playbackHandoff = null;
        }
        if (CanComposePlaybackOnCanvas && compositeFrame is { } frame && TryGetCanvasPlaybackTime(sceneDocument, out var evaluated))
        {
            DrawPlayback(context, board, sceneDocument, frame, evaluated);
            if (!ReferenceEquals(renderedVideo, frame))
            {
                renderedVideo = frame;
                presentedPreviewSequence = ++previewSequence;
            }
            return;
        }

        if (!WaitingForPauseFrame)
        {
            PresentScene(sceneDocument);
        }
        if (playbackHandoff is { IsHolding: true } && CanComposePlaybackOnCanvas)
        {
            DrawPlayback(context, board, sceneDocument, null, default);
            return;
        }
        if (sceneSurface.Bitmap is { } bitmap)
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), board);
            if ((FrameDrawn is not null || retiringHandoff?.IsHolding == true) && displayedSourceFrame is { } presented)
            {
                context.Custom(new PlaybackFrameDrawMarker(board, presented, FrameDrawn, retiringHandoff, playbackPresenter));
            }
        }
        if (!CanComposePlaybackOnCanvas && video is not null &&
            (lastPlaybackProbe == 0 || Stopwatch.GetElapsedTime(lastPlaybackProbe) >= TimeSpan.FromSeconds(2)))
        {
            lastPlaybackProbe = Stopwatch.GetTimestamp();
            playbackPresenter ??= new(OnPlaybackAvailabilityChanged);
            context.Custom(new PlaybackCanvasDrawOperation(playbackPresenter, board, new(sceneDocument, default, null, directory, null, null)));
        }
    }

    private void DrawPlayback(DrawingContext context, Rect board, ProjectDocument sceneDocument, SdrVideoFrame? frame, MediaTime time)
    {
        var presenter = playbackPresenter!;
        var input = new PlaybackCanvasFrame(sceneDocument, time, frame, directory, fontCatalog, playbackHandoff);
        if (playbackHandoff is not null && presenter.FindPresentation(input) is null && sceneSurface.Bitmap is { } bitmap)
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), board);
        }
        context.Custom(new PlaybackCanvasDrawOperation(presenter, board, input, FrameDrawn, playbackPresentationLifetime));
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
        if (playbackHandoff is { IsHolding: true } handoff && !playbackPresentationLifetime.CanBeCanceled)
        {
            retiringHandoff = handoff;
            playbackHandoff = null;
        }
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
        playbackHandoff?.End();
        playbackHandoff = null;
        retiringHandoff?.End();
        retiringHandoff = null;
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
