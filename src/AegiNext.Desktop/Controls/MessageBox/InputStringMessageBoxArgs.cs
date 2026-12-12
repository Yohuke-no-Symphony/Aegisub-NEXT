namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>指定文字草稿、编辑方式与确认时的约束。</summary>
public record InputStringMessageBoxArgs : MessageBoxInputArgs
{
    public string Value { get; init; } = string.Empty;
    public bool UseTextArea { get; init; }
    public bool UseCodeEditor { get; init; }
    public int? MaxLength { get; init; }
    public bool Trim { get; init; }
    public bool RejectBlank { get; init; }
    public bool RejectControlCharacters { get; init; }
    public bool SelectInitialValue { get; init; } = true;

    /// <summary>校验确认时将返回的文本。回调可在输入变化和尝试确认时重复调用。</summary>
    public Func<string, bool>? OnValidation { get; init; }

    internal string ValidationErrorKey { get; init; } = "Workbench.TextInputInvalid";
}
