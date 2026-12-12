namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>指定输入窗口的字段标题、说明和取消按钮。</summary>
public record MessageBoxInputArgs : MessageBoxArgs
{
    public string Label { get; init; } = string.Empty;
    public string Hint { get; init; } = string.Empty;
    public bool ShowCancel { get; init; } = true;
    internal Func<string>? LabelProvider { get; init; }
    internal Func<string>? HintProvider { get; init; }
}
