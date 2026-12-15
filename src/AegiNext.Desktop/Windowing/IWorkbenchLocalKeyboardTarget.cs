using Avalonia.Input;

namespace AegiNext.Desktop.Windowing;

internal interface IWorkbenchLocalKeyboardTarget
{
    /// <summary>Indicates that the current focus should be assigned to the local button that handles the control.</summary>
    bool OwnsLocalKey(Key key, KeyModifiers modifiers, IInputElement focusedElement);
}
