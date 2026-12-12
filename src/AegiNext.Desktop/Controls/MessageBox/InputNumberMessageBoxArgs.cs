namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>指定数值草稿、范围、精度及步进方式。</summary>
public record InputNumberMessageBoxArgs : MessageBoxInputArgs
{
    public bool IsInt { get; init; }
    public double Value { get; init; }
    public double? Minimum { get; init; }
    public double? Maximum { get; init; }
    public bool ShowUpDown { get; init; }
    public bool EnableLabelDrag { get; init; }
}
