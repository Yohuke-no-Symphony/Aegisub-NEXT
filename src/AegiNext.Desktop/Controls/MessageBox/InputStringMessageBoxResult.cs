namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>确认时返回输入文字。取消时值为空。</summary>
public sealed record InputStringMessageBoxResult(MessageBoxAction Action, string? Value) : MessageBoxResult(Action);
