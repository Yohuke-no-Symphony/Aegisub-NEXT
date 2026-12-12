using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>指定模态窗口的所有者、正文和可选初始尺寸。</summary>
public record MessageBoxArgs
{
    public required Window Owner { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string OkButtonText { get; init; } = string.Empty;
    public string CancelButtonText { get; init; } = string.Empty;
    public double? Width { get; init; }
    public double? Height { get; init; }
    public CancellationToken CancellationToken { get; init; }
    internal Action<Window>? RegisterWindow { get; init; }
    internal Func<string>? TitleProvider { get; init; }
    internal Func<string>? MessageProvider { get; init; }
    internal Func<string>? OkButtonTextProvider { get; init; }
    internal Func<string>? CancelButtonTextProvider { get; init; }
}
