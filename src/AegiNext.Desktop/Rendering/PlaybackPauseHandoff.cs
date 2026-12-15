namespace AegiNext.Desktop.Rendering;

internal sealed class PlaybackPauseHandoff(PlaybackPauseHandoff? interruptedPause = null)
{
    private readonly object presentation = interruptedPause?.presentation ?? new();
    private volatile bool holding;

    internal bool IsHolding => holding;

    internal bool SharesPresentationWith(PlaybackPauseHandoff? other) => ReferenceEquals(presentation, other?.presentation);

    internal void Begin() => holding = true;

    internal void End() => holding = false;
}
