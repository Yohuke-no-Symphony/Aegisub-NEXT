namespace AegiNext.Desktop.Speech;

// DirectML can retain a compiled graph for each input shape until the worker exits.
// Each phase can introduce one shape. Never alternate between input lengths, and
// never let the shape of a video fragment determine how a library sample is encoded.
internal sealed class SpeakerGpuReviewLayout
{
    private int? primaryFrames;
    private int? enrollmentFrames;
    private bool reviewing;

    internal bool AcceptsSingle(int sampleCount, bool enrollment = false)
    {
        if (reviewing)
        {
            return false;
        }
        var frames = SpeakerFeatureBank.FrameCount(sampleCount);
        if (enrollment)
        {
            enrollmentFrames ??= frames;
            return enrollmentFrames == frames;
        }
        if (enrollmentFrames.HasValue)
        {
            return false;
        }
        primaryFrames ??= frames;
        return primaryFrames == frames;
    }

    internal void BeginWindows() => reviewing = true;
}
