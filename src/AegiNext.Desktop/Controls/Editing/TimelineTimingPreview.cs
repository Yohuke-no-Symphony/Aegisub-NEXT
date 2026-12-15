using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>The new subtitle temporary time range provided at the application layer does not modify the project snapshot.</summary>
public sealed record TimelineTimingPreview(Guid CueId, MediaTime Start, MediaTime End);
