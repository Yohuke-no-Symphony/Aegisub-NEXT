using AegiNext.Desktop.I18n;
using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>将可持久化快捷键转换为当前平台的可读按键名称。</summary>
public static class ShortcutGestureFormatter
{
    /// <summary>按组合键顺序返回各按键名称；禁用的快捷键返回空列表。</summary>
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

    /// <summary>为菜单、错误提示和辅助功能生成可读的组合键文本。</summary>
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
