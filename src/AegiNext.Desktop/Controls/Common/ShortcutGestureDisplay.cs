using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using Avalonia.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>The shortcut keys are displayed using a binding badge; only the display is changed, and the binding or recorded input remains unchanged.</summary>
public sealed class ShortcutGestureDisplay : UserControl
{
    public static readonly StyledProperty<string> GestureProperty =
        AvaloniaProperty.Register<ShortcutGestureDisplay, string>(nameof(Gesture), string.Empty);

    private readonly WrapPanel keys = new() { Orientation = Orientation.Horizontal };

    /// <summary>Created a button display that uses shared themes and fonts.</summary>
    public ShortcutGestureDisplay()
    {
        Content = keys;
        VerticalContentAlignment = VerticalAlignment.Center;
        ClipToBounds = true;
        AttachedToVisualTree += (_, _) =>
        {
            Localization.LanguageChanged += OnLanguageChanged;
            OnLanguageChanged(null, EventArgs.Empty);
        };
        DetachedFromVisualTree += (_, _) => Localization.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (ShortcutModifierPair.Parse(Gesture) != KeyModifiers.None)
        {
            UpdateKeys();
        }
    }

    public string Gesture
    {
        get => GetValue(GestureProperty);
        set => SetValue(GestureProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GestureProperty)
        {
            UpdateKeys();
        }
    }

    private void UpdateKeys()
    {
        IReadOnlyList<string> keycaps;
        string accessibleName;
        try
        {
            keycaps = ShortcutGestureFormatter.GetKeycaps(Gesture);
            accessibleName = ShortcutGestureFormatter.Format(Gesture);
        }
        catch (InvalidDataException)
        {
            keycaps = [Gesture];
            accessibleName = Gesture;
        }

        keys.Children.Clear();
        foreach (var keycap in keycaps)
        {
            keys.Children.Add(new Border
            {
                Classes = { "shortcut-key" },
                Child = new TextBlock { Text = keycap }
            });
        }

        AutomationProperties.SetName(this, accessibleName);
    }
}
