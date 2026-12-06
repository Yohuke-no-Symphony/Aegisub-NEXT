namespace AegiNext.Desktop.Editing;

internal sealed class TimelineAudioTrackHeightChangedEventArgs(TimelineAudioTrack track, double height) : EventArgs
{
    internal TimelineAudioTrack Track { get; } = track;
    internal double Height { get; } = height;
}
