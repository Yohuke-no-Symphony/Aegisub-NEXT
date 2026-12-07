using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

internal sealed class ModifierPairTracker
{
    private readonly HashSet<PhysicalKey> pressed = [];

    internal IReadOnlyCollection<PhysicalKey> PressedKeys => pressed;

    internal bool HasPressedKeys => pressed.Count > 0;

    internal bool IsPressed(PhysicalKey key) => pressed.Contains(key);

    internal KeyModifiers Press(PhysicalKey key)
    {
        var modifier = ShortcutModifierPair.GetModifier(key);
        if (modifier == KeyModifiers.None || !pressed.Add(key) || pressed.Count != 2)
        {
            return KeyModifiers.None;
        }

        return pressed.All(other => ShortcutModifierPair.GetModifier(other) == modifier) ? modifier : KeyModifiers.None;
    }

    internal bool Release(PhysicalKey key) => pressed.Remove(key);

    internal void Clear() => pressed.Clear();
}
