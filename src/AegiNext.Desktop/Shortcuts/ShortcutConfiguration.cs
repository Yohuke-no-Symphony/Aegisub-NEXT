using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>Unify the parsing, standardization, and validation of application shortcuts. In case of conflicts, compare the actual keys with the modifier keys.</summary>
public static class ShortcutConfiguration
{
    private const KeyModifiers SUPPORTED_MODIFIERS = KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Alt | KeyModifiers.Shift;
    private static readonly HashSet<string> keyNames = new(Enum.GetNames<Key>(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Avoid repeating commands, illegal gestures, and duplicate key shortcuts on this platform. Empty gestures do not occupy any keys.</summary>
    public static void Validate(IEnumerable<ShortcutBinding?> bindings, bool? isMacOs = null)
    {
        if (FindConflict(bindings, isMacOs) is { } conflict)
        {
            throw new InvalidDataException($"Shortcut {conflict.Gesture} is already assigned to another command.");
        }
    }

    /// <summary>Validate all formats and return the first set of actual conflicts; the original binding of the same command is only occupied once.</summary>
    public static ShortcutConflict? FindConflict(IEnumerable<ShortcutBinding?> bindings, bool? isMacOs = null)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var commands = new HashSet<WorkbenchCommand>();
        var gestures = new Dictionary<ShortcutGesture, WorkbenchCommand>();
        ShortcutConflict? conflict = null;
        foreach (var binding in bindings)
        {
            if (binding is null || !Enum.IsDefined(binding.Command) || !commands.Add(binding.Command))
            {
                throw new InvalidDataException("The shortcut configuration contains an unknown or duplicate command.");
            }

            if (binding.Gesture is null)
            {
                throw new InvalidDataException("The shortcut text cannot be null. Use an empty string to disable the shortcut.");
            }

            if (ParseBinding(binding.Gesture, isMacOs ?? OperatingSystem.IsMacOS()) is not { } gesture)
            {
                continue;
            }

            if (binding.Command == WorkbenchCommand.HOLD_SUBTITLE_PREVIEW && !gesture.IsModifierPair)
            {
                throw new InvalidDataException("Assign the left and right keys of the same modifier to hold the subtitle preview loop.");
            }

            if (!gestures.TryAdd(gesture, binding.Command))
            {
                conflict ??= new(NormalizeGesture(binding.Gesture, isMacOs), gestures[gesture], binding.Command);
            }
        }

        return conflict;
    }

    /// <summary>Standardize the effective text into persistent gesture notation; write the current platform's primary modifier keys as CmdOrCtrl.</summary>
    public static string NormalizeGesture(string gesture, bool? isMacOs = null)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        var mac = isMacOs ?? OperatingSystem.IsMacOS();
        return ParseBinding(gesture, mac) switch
        {
            null => string.Empty,
            { IsModifierPair: true } pair => ShortcutModifierPair.Format(pair.Modifiers),
            { } key => FormatGesture(key.Key, key.Modifiers, mac)
        };
    }

    /// <summary>Standardize the results of key capture process; purely decorative keys or undefined keys should be rejected.</summary>
    public static string FormatGesture(Key key, KeyModifiers modifiers, bool? isMacOs = null)
    {
        ValidateKey(key, modifiers);
        var primary = (isMacOs ?? OperatingSystem.IsMacOS()) ? KeyModifiers.Meta : KeyModifiers.Control;
        var parts = new List<string>();
        if ((modifiers & primary) != 0)
        {
            parts.Add("CmdOrCtrl");
            modifiers &= ~primary;
        }

        if ((modifiers & KeyModifiers.Control) != 0)
        {
            parts.Add("Control");
        }

        if ((modifiers & KeyModifiers.Meta) != 0)
        {
            parts.Add("Meta");
        }

        if ((modifiers & KeyModifiers.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((modifiers & KeyModifiers.Shift) != 0)
        {
            parts.Add("Shift");
        }

        parts.Add(key == Key.Enter ? nameof(Key.Enter) : key.ToString());
        return string.Join('+', parts);
    }

    internal static KeyGesture? Parse(string text, bool isMacOs) => ParseBinding(text, isMacOs)?.ToKeyGesture();

    internal static ShortcutGesture? ParseBinding(string text, bool isMacOs)
    {
        if (text.Length > 128 || text.Any(char.IsControl))
        {
            throw new InvalidDataException("The shortcut text contains control characters or exceeds the length limit.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            var trimmed = text.Trim();
            var modifier = ShortcutModifierPair.Parse(trimmed);
            if (modifier != KeyModifiers.None)
            {
                return new(Key.None, modifier);
            }

            var gesture = KeyGesture.Parse(ResolveModifiers(trimmed, isMacOs));
            ValidateKey(gesture.Key, gesture.KeyModifiers);
            return new(gesture.Key, gesture.KeyModifiers);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            throw new InvalidDataException("The shortcut format is invalid.", error);
        }
    }

    private static string ResolveModifiers(string text, bool isMacOs)
    {
        if (text == "+")
        {
            text = nameof(Key.OemPlus);
        }
        else if (text.EndsWith("++", StringComparison.Ordinal))
        {
            text = text[..^1] + nameof(Key.OemPlus);
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (!keyNames.Contains(parts[^1]))
        {
            throw new InvalidDataException("The shortcut must include a valid named key.");
        }

        var modifiers = KeyModifiers.None;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            var modifier = parts[index].ToUpperInvariant() switch
            {
                "CMDORCTRL" => isMacOs ? KeyModifiers.Meta : KeyModifiers.Control,
                "CTRL" or "CONTROL" => KeyModifiers.Control,
                "CMD" or "META" => KeyModifiers.Meta,
                "ALT" => KeyModifiers.Alt,
                "SHIFT" => KeyModifiers.Shift,
                _ => throw new InvalidDataException("The shortcut contains an unknown modifier.")
            };
            if ((modifiers & modifier) != 0)
            {
                throw new InvalidDataException("The shortcut contains a duplicate modifier.");
            }

            modifiers |= modifier;
            parts[index] = modifier.ToString();
        }

        return string.Join('+', parts);
    }

    private static void ValidateKey(Key key, KeyModifiers modifiers)
    {
        if (!Enum.IsDefined(key) || key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
            Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed ||
            (modifiers & ~SUPPORTED_MODIFIERS) != 0)
        {
            throw new InvalidDataException("The shortcut must include a valid non-modifier key.");
        }
    }
}
