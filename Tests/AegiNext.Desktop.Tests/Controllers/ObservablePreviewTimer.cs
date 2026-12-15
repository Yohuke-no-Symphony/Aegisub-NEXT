namespace AegiNext.Desktop.Tests.Controllers;

internal sealed class ObservablePreviewTimer(ObservablePreviewTimeProvider clock, TimerCallback callback, object? state) : ITimer
{
    internal long NextTick { get; set; } = long.MaxValue;
    internal long PeriodTicks { get; set; }
    internal bool IsDisposed { get; set; }

    /// <summary>Rearrange the trigger time and cycle according to the current simulated clock.</summary>
    public bool Change(TimeSpan dueTime, TimeSpan period)
    {
        return clock.Schedule(this, dueTime, period);
    }

    /// <summary>Remove the timer from the analog clock.</summary>
    public void Dispose()
    {
        clock.Remove(this);
    }

    /// <summary>Simultaneously removes the simulated timers and returns any completed release operations.</summary>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    internal void Invoke()
    {
        callback(state);
    }
}
