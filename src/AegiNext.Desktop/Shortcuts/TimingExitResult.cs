using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>The precise interval for exiting the operation is determined by the next session. Terminating this session will not result in the creation of the next session.</summary>
public sealed record TimingExitResult(TimingSession Session, Guid CueId, MediaTime Start, MediaTime End);
