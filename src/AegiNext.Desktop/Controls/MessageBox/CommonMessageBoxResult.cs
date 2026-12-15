namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Records the operations performed in regular dialog boxes.</summary>
public sealed record CommonMessageBoxResult(MessageBoxAction Action) : MessageBoxResult(Action);
