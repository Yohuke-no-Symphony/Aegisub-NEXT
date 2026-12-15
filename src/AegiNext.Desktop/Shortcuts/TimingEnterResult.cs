using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>Enter the editing plan for the operation; at IsRepeated, the caller does not need to modify the subtitle again.</summary>
public sealed record TimingEnterResult(TimingSession Session, Guid CueId, MediaTime Start, bool IsNew, bool IsRepeated);
