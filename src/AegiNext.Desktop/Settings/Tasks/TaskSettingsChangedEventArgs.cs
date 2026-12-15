namespace AegiNext.Desktop.Settings.Tasks;

/// <summary>Carry the confirmed maximum number of tasks that can be processed simultaneously.</summary>
public sealed class TaskSettingsChangedEventArgs(int maximumConcurrentTasks) : EventArgs
{
    public int MaximumConcurrentTasks { get; } = maximumConcurrentTasks;
}
