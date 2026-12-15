using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>When confirmation is required, the selected linear color is returned. When cancellation or disabling is performed, an empty value is returned.</summary>
public sealed record InputColorMessageBoxResult(MessageBoxAction Action, SceneColor? Value) : MessageBoxResult(Action);
