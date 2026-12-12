namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>记录普通对话框的操作选择。</summary>
public sealed record CommonMessageBoxResult(MessageBoxAction Action) : MessageBoxResult(Action);
