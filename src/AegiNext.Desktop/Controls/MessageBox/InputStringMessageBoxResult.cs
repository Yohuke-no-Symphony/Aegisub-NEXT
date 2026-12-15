namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Returns the input text when confirmation is requested. If the operation is canceled, the value will be empty.</summary>
public sealed record InputStringMessageBoxResult(MessageBoxAction Action, string? Value) : MessageBoxResult(Action);
