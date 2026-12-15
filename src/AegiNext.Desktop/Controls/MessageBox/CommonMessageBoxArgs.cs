using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Specify the operations, icons, and optional details for the confirmation window.</summary>
public record CommonMessageBoxArgs : MessageBoxArgs
{
    public PathIcon? Icon { get; init; }
    public MessageBoxIcon IconKind { get; init; } = MessageBoxIcon.INFO;
    public string ThirdButtonText { get; init; } = string.Empty;
    public bool ShowCancel { get; init; }
    public bool ShowThird { get; init; }
    public MessageBoxAction DefaultAction { get; init; } = MessageBoxAction.OK;
    public string Detail { get; init; } = string.Empty;
    public string Footer { get; init; } = string.Empty;
    internal Func<string>? ThirdButtonTextProvider { get; init; }
    internal Func<string>? DetailProvider { get; init; }
    internal Func<string>? FooterProvider { get; init; }
}
