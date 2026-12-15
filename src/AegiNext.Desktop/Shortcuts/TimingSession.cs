using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>Immutable subtitle entries can be entered/exited during the timing process. The calling party only commits the returned new status after the project is successfully edited.</summary>
public sealed record TimingSession
{
    /// <summary>Start a new conversation; a new subtitle is created every time you enter.</summary>
    public TimingSession()
    {
    }

    private TimingSession(Guid? activeCueId, MediaTime? activeStart)
    {
        ActiveCueId = activeCueId;
        ActiveStart = activeStart;
    }

    public Guid? ActiveCueId { get; }
    public MediaTime? ActiveStart { get; }

    /// <summary>Enter a new sentence; repeating this does not change the start time or subtitle identification.</summary>
    public TimingEnterResult Enter(MediaTime position)
    {
        if (ActiveCueId is { } activeId)
        {
            return new(this, activeId, ActiveStart!.Value, false, true);
        }

        var cueId = Guid.NewGuid();
        return new(new(cueId, position), cueId, position, true, false);
    }

    /// <summary>End the current sentence and retain an accurate duration; do not modify the project when not in use. A non-positive duration will be explicitly rejected.</summary>
    public TimingExitResult? Exit(MediaTime position)
    {
        if (ActiveCueId is not { } cueId)
        {
            return null;
        }

        var start = ActiveStart!.Value;
        if (position <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "The exit time must be later than the entry time.");
        }

        return new(new(), cueId, start, position);
    }

    /// <summary>Reset the session after switching to media, project, or jumping to the playback head, and cancel the unfinished timing state.</summary>
    public TimingSession Reset()
    {
        return ActiveCueId is null ? this : new();
    }
}
