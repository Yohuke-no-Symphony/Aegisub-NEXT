namespace AegiNext.Core.Timing;

/// <summary>
/// Translate the media origin to the project zero point. The default value is an identity mapping, without any speed or clip semantics.
/// </summary>
public readonly record struct MediaTimelineMapping
{
    /// <summary>
    /// Specify the media time corresponding to the zero point of the project.
    /// </summary>
    public MediaTimelineMapping(MediaTime origin)
    {
        Origin = origin;
    }

    public MediaTime Origin { get; }

    /// <summary>
    /// Map media time accurately to project time.
    /// </summary>
    public MediaTime ToProjectTime(MediaTime mediaTime)
    {
        return mediaTime - Origin;
    }

    /// <summary>
    /// Map the project time accurately back to the media time.
    /// </summary>
    public MediaTime ToMediaTime(MediaTime projectTime)
    {
        return projectTime + Origin;
    }
}
