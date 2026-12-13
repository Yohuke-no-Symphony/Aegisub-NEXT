using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>确认时返回选定的线性色，取消或关闭时返回空值。</summary>
public sealed record InputColorMessageBoxResult(MessageBoxAction Action, SceneColor? Value) : MessageBoxResult(Action);
