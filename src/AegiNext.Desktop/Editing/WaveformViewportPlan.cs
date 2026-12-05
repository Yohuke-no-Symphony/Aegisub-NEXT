using AegiNext.Media.Analysis;

namespace AegiNext.Desktop.Editing;

internal sealed record WaveformViewportPlan(WaveformAnalysisRequest Visible, WaveformAnalysisRequest Analysis)
{
    internal bool Covers(WaveformAnalysisRequest visible)
    {
        return Analysis.SamplesPerBucket == visible.SamplesPerBucket && Analysis.Mode == visible.Mode &&
            Analysis.Start <= visible.Start && Analysis.End >= visible.End;
    }
}
