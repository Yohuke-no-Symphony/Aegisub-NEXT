namespace AegiNext.Desktop.Settings.TimingPostProcessor;

/// <summary>The draft has a separate millisecond field in the subsequent processor.</summary>
public enum TimingPostProcessorField
{
    LEAD_IN,
    LEAD_OUT,
    MAXIMUM_GAP,
    MAXIMUM_OVERLAP,
    START_BEFORE,
    START_AFTER,
    END_BEFORE,
    END_AFTER

}
