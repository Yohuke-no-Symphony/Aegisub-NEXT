namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Specify the draft value, range, precision, and stepping method.</summary>
public record InputNumberMessageBoxArgs : MessageBoxInputArgs
{
    public bool IsInt { get; init; }
    public double Value { get; init; }
    public double? Minimum { get; init; }
    public double? Maximum { get; init; }
    public bool ShowUpDown { get; init; }
    public bool EnableLabelDrag { get; init; }
}
