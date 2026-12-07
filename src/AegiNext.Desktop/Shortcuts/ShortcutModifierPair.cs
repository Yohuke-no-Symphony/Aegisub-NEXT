using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

internal static class ShortcutModifierPair
{
    internal static string Format(KeyModifiers modifier) => modifier switch
    {
        KeyModifiers.Control => "LeftCtrl+RightCtrl",
        KeyModifiers.Meta => "LeftMeta+RightMeta",
        KeyModifiers.Alt => "LeftAlt+RightAlt",
        KeyModifiers.Shift => "LeftShift+RightShift",
        _ => throw new ArgumentOutOfRangeException(nameof(modifier))
    };

    internal static KeyModifiers Parse(string text)
    {
        var separator = text.IndexOf('+');
        if (separator < 0)
        {
            return KeyModifiers.None;
        }

        var left = text[..separator].Trim().ToUpperInvariant();
        var right = text[(separator + 1)..].Trim().ToUpperInvariant();
        return (left, right) switch
        {
            ("LEFTCTRL", "RIGHTCTRL") or ("RIGHTCTRL", "LEFTCTRL") => KeyModifiers.Control,
            ("LEFTMETA", "RIGHTMETA") or ("RIGHTMETA", "LEFTMETA") => KeyModifiers.Meta,
            ("LEFTALT", "RIGHTALT") or ("RIGHTALT", "LEFTALT") => KeyModifiers.Alt,
            ("LEFTSHIFT", "RIGHTSHIFT") or ("RIGHTSHIFT", "LEFTSHIFT") => KeyModifiers.Shift,
            _ => KeyModifiers.None
        };
    }

    internal static PhysicalKey GetPhysicalKey(KeyEventArgs e) => e.PhysicalKey != PhysicalKey.None ? e.PhysicalKey : e.Key switch
    {
        Key.LeftCtrl => PhysicalKey.ControlLeft,
        Key.RightCtrl => PhysicalKey.ControlRight,
        Key.LWin => PhysicalKey.MetaLeft,
        Key.RWin => PhysicalKey.MetaRight,
        Key.LeftAlt => PhysicalKey.AltLeft,
        Key.RightAlt => PhysicalKey.AltRight,
        Key.LeftShift => PhysicalKey.ShiftLeft,
        Key.RightShift => PhysicalKey.ShiftRight,
        _ => PhysicalKey.None
    };

    internal static KeyModifiers GetModifier(PhysicalKey key) => key switch
    {
        PhysicalKey.ControlLeft or PhysicalKey.ControlRight => KeyModifiers.Control,
        PhysicalKey.MetaLeft or PhysicalKey.MetaRight => KeyModifiers.Meta,
        PhysicalKey.AltLeft or PhysicalKey.AltRight => KeyModifiers.Alt,
        PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight => KeyModifiers.Shift,
        _ => KeyModifiers.None
    };
}
