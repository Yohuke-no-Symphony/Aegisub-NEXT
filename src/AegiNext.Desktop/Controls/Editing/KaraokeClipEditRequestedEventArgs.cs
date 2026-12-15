using Avalonia;

namespace AegiNext.Desktop.Controls;

/// <summary>Provide stable clip identities and rectangular anchors within axes. The dynamics and transactions are managed by the host.</summary>
public sealed class KaraokeClipEditRequestedEventArgs(Guid subtitleId, Guid clipId, Rect anchor) : EventArgs
{
    public Guid SubtitleId { get; } = subtitleId;
    public Guid ClipId { get; } = clipId;
    public Rect Anchor { get; } = anchor;
}
