using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>In the row of the list, enter the draft and bind it separately from the committed items.</summary>
public sealed class ShortcutSettingRow : INotifyPropertyChanged
{
    private string gesture;

    /// <summary>Create editable rows using stable commands, localized names, and original gestures.</summary>
    public ShortcutSettingRow(WorkbenchCommand command, string displayName, string gesture)
    {
        if (!Enum.IsDefined(command))
        {
            throw new ArgumentOutOfRangeException(nameof(command));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(gesture);
        Command = command;
        DisplayName = displayName;
        this.gesture = gesture;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public WorkbenchCommand Command { get; }
    public string DisplayName { get; }
    public string Gesture
    {
        get => gesture;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (gesture != value)
            {
                gesture = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Validate and generate independent bindings; uniqueness at the configuration level is verified by ShortcutConfiguration.Validate.</summary>
    public ShortcutBinding ToBinding(bool? isMacOs = null)
    {
        return new(Command, ShortcutConfiguration.NormalizeGesture(Gesture, isMacOs));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new(name));
    }
}
