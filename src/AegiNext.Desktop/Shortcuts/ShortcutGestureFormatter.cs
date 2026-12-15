using AegiNext.Desktop.I18n;
using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>Converts the persistent shortcut keys into names that are easy to understand on the current platform.</summary>
public static class ShortcutGestureFormatter
{
    /// <summary>Return the names of each key in the order of the compose keys; disabled shortcut keys return an empty list.</summary>
    public static IReadOnlyList<string> GetKeyLabels(string gesture, bool? isMacOs = null)
        => GetDisplayKeys(gesture, isMacOs ?? OperatingSystem.IsMacOS(), keycaps: false);

    internal static IReadOnlyList<string> GetKeycaps(string gesture, bool? isMacOs = null)
        => GetDisplayKeys(gesture, isMacOs ?? OperatingSystem.IsMacOS(), keycaps: true);

    private static IReadOnlyList<string> GetDisplayKeys(string gesture, bool mac, bool keycaps)
    {
        var normalized = ShortcutConfiguration.NormalizeGesture(gesture, mac);
        if (normalized.Length == 0)
        {
            return [];
        }

        var modifier = ShortcutModifierPair.Parse(normalized);
        if (modifier != KeyModifiers.None)
        {
            var name = modifier switch
            {
                KeyModifiers.Control => "Ctrl",
                KeyModifiers.Meta => mac ? "Cmd" : "Win",
                KeyModifiers.Alt => mac ? "Option" : "Alt",
                KeyModifiers.Shift => "Shift",
                _ => throw new ArgumentOutOfRangeException(nameof(gesture))
            };
            var label = keycaps ? FormatKeycap(name, mac) : name;
            return Localization.IsInitialized
                ? [Localization.Format("Settings.ShortcutLeftKey", label), Localization.Format("Settings.ShortcutRightKey", label)]
                : [$"L {label}", $"R {label}"];
        }

        var labels = normalized.Split('+').Select(part => FormatKeyLabel(part, mac));
        return (keycaps ? labels.Select(label => FormatKeycap(label, mac)) : labels).ToArray();
    }

    private static string FormatKeyLabel(string part, bool mac) => part switch
    {
        "CmdOrCtrl" => mac ? "Cmd" : "Ctrl",
        "Control" => "Ctrl",
        "Meta" => mac ? "Cmd" : "Win",
        "Back" => "Backspace",
        "Escape" => "Esc",
        "OemComma" => ",",
        "OemPeriod" => ".",
        "OemPlus" => "+",
        "OemMinus" => "-",
        "OemQuestion" => "/",
        "OemSemicolon" => ";",
        "OemQuotes" => "'",
        "OemOpenBrackets" => "[",
        "OemCloseBrackets" => "]",
        "OemPipe" => "\\",
        "OemTilde" => "`",
        _ when part.Length == 2 && part[0] == 'D' && char.IsAsciiDigit(part[1]) => part[1].ToString(),
        _ => part
    };

    /// <summary>Generate readable combination key text for menus, error messages, and accessibility features.</summary>
    public static string Format(string gesture, bool? isMacOs = null)
    {
        return string.Join('+', GetKeyLabels(gesture, isMacOs));
    }

    private static string FormatKeycap(string label, bool mac) => label switch
    {
        "Cmd" => "⌘cmd",
        "Ctrl" when mac => "⌃control",
        "Alt" or "Option" when mac => "⌥option",
        "Shift" => mac ? "⇧shift" : "⇧Shift",
        "Win" => "⊞Win",
        "Esc" when mac => "⎋Esc",
        "Enter" => mac ? "⏎Return" : "↵Enter",
        "Tab" => "⇥Tab",
        "Backspace" => "⌫Backspace",
        "Delete" when mac => "⌦Delete",
        "CapsLock" or "Capital" => "⇪Caps Lock",
        "Left" => "←",
        "Right" => "→",
        "Up" => "↑",
        "Down" => "↓",
        "Home" when mac => "↖Home",
        "End" when mac => "↘End",
        "PageUp" or "Prior" when mac => "⇞Page Up",
        "PageDown" or "Next" when mac => "⇟Page Down",
        "Apps" when !mac => "☰Menu",
        _ => label
    };
}
