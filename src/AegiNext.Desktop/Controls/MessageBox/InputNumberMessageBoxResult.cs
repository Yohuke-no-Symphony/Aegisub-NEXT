namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>确认时返回解析后的数值。取消时值为空。</summary>
public sealed record InputNumberMessageBoxResult(MessageBoxAction Action, double? Value) : MessageBoxResult(Action);
