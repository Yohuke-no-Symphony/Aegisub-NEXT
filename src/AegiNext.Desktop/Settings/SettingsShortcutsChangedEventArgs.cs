using System.Collections.Immutable;
using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Settings;

/// <summary>The complete binding collection that has passed the unified shortcut validation.</summary>
public sealed class SettingsShortcutsChangedEventArgs(ImmutableArray<ShortcutBinding> bindings) : EventArgs
{
    public ImmutableArray<ShortcutBinding> Bindings { get; } = bindings;
}
