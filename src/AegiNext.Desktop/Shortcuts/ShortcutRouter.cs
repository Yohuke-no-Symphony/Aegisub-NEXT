using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>Precise shortcut keys within the application are utilized, while the editing buttons for text input controls remain intact.</summary>
public sealed class ShortcutRouter
{
    private readonly Dictionary<ShortcutGesture, WorkbenchCommand> commands = [];

    /// <summary>Verify and copy the binding. Any subsequent changes to the settings will not affect the existing routing instances.</summary>
    public ShortcutRouter(IEnumerable<ShortcutBinding> bindings, bool? isMacOs = null)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var copy = bindings.ToArray();
        ShortcutConfiguration.Validate(copy, isMacOs);
        foreach (var binding in copy)
        {
            if (ShortcutConfiguration.ParseBinding(binding.Gesture, isMacOs ?? OperatingSystem.IsMacOS()) is { } gesture)
            {
                commands.Add(gesture, binding.Command);
            }
        }
    }

    /// <summary>Match both the main key and the modifier keys. If false is returned, the caller should not mark the event as processed.</summary>
    public bool TryResolve(Key key, KeyModifiers modifiers, bool isTextInput, out WorkbenchCommand command)
    {
        command = default;
        if (key == Key.None || !commands.TryGetValue(new(key, modifiers), out command))
        {
            return false;
        }
        return command is WorkbenchCommand.END_TEXT_INPUT or WorkbenchCommand.ADVANCE_SUBTITLE_ROW or
                   WorkbenchCommand.INSERT_SUBTITLE_LINE_BREAK || !isTextInput || !ProtectsTextInput(key, modifiers);
    }

    internal bool TryResolveModifierPair(KeyModifiers modifier, out WorkbenchCommand command)
        => commands.TryGetValue(new(Key.None, modifier), out command);

    private static bool ProtectsTextInput(Key key, KeyModifiers modifiers)
    {
        if (key is >= Key.F1 and <= Key.F24)
        {
            return false;
        }

        if (key is Key.Space or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or
            Key.Back or Key.Delete or Key.Insert or Key.Tab or Key.Enter or Key.Escape)
        {
            return true;
        }

        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0 ||
            (modifiers & KeyModifiers.Alt) != 0 && (modifiers & KeyModifiers.Meta) == 0)
        {
            return true;
        }

        return key is Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y;
    }
}
