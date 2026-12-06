namespace AegiNext.Desktop.Editing;

/// <summary>本机时间线音频轨道的显示高度，单位为 DIP。</summary>
public sealed record TimelineAudioTrackHeights
{
    public const double MINIMUM = 32;
    public const double MAXIMUM = 240;

    public double Spectrogram { get; init; } = 68;
    public double Waveform { get; init; } = 44;

    internal bool IsValid => IsValidHeight(Spectrogram) && IsValidHeight(Waveform);

    internal static bool IsValidHeight(double height) => height is >= MINIMUM and <= MAXIMUM;

    internal double HeightFor(TimelineAudioTrack track) => track == TimelineAudioTrack.SPECTROGRAM ? Spectrogram : Waveform;

    internal TimelineAudioTrackHeights WithHeight(TimelineAudioTrack track, double height) => track == TimelineAudioTrack.SPECTROGRAM
        ? this with { Spectrogram = height }
        : this with { Waveform = height };
}
