using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

internal readonly record struct ShortcutGesture(Key Key, KeyModifiers Modifiers)
{
    internal bool IsModifierPair => Key == Key.None;

    internal KeyGesture? ToKeyGesture() => IsModifierPair ? null : new(Key, Modifiers);
}
