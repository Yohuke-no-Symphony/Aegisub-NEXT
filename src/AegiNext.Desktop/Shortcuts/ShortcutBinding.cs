namespace AegiNext.Desktop.Shortcuts;

/// <summary>A persistent shortcut key for commands; an empty string disables it. On platforms where CmdOrCtrl is used, it will be interpreted according to the platform's settings.</summary>
public sealed record ShortcutBinding(WorkbenchCommand Command, string Gesture);
