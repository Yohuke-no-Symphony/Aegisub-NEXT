namespace AegiNext.Core.Editing;

/// <summary>CROP: Maintain the original phase and adjust the local offset; STRETCH: Precise scaling of the local time; overall movement with preserved offset.</summary>
public enum TimelineEditMode
{
    CROP,
    STRETCH
}
