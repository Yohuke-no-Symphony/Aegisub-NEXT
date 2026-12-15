namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Returns the resolved value upon confirmation. If canceled, the value will be empty.</summary>
public sealed record InputNumberMessageBoxResult(MessageBoxAction Action, double? Value) : MessageBoxResult(Action);
