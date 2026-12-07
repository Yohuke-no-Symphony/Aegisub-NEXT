using AegiNext.Desktop.Shortcuts;
using Avalonia.Input;

namespace AegiNext.Desktop.Windowing;

internal interface IWorkbenchHeldShortcutTarget
{
    Action? TryBeginHeldShortcut(WorkbenchCommand command, IInputElement focusedElement);
}
