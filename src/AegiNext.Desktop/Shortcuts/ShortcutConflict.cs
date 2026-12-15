namespace AegiNext.Desktop.Shortcuts;

/// <summary>The standardized shortcut keys and the two commands that use them do not depend on the interface or localization text.</summary>
public sealed record ShortcutConflict(string Gesture, WorkbenchCommand FirstCommand, WorkbenchCommand SecondCommand);
