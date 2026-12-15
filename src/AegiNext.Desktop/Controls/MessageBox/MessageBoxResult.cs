namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Records the actions taken at the end of the window. Includes confirmation, cancellation, third-party actions, and window closure.</summary>
public record MessageBoxResult(MessageBoxAction Action)
{
    public bool IsConfirmed => Action == MessageBoxAction.OK;
}
