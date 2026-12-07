using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Tests.Shortcuts;

public sealed class ShortcutGestureFormatterTests
{
    [Theory]
    [InlineData(true, "CmdOrCtrl+Control+Alt+Shift+K", "⌘cmd|⌃control|⌥option|⇧shift|K")]
    [InlineData(false, "CmdOrCtrl+Meta+Alt+Shift+K", "Ctrl|⊞Win|Alt|⇧Shift|K")]
    [InlineData(true, "meta+OemComma", "⌘cmd|,")]
    [InlineData(false, "shift+ctrl+s", "Ctrl|⇧Shift|S")]
    [InlineData(true, "Cmd+Left", "⌘cmd|←")]
    [InlineData(true, "Escape", "⎋Esc")]
    [InlineData(true, "Back", "⌫Backspace")]
    [InlineData(true, "Delete", "⌦Delete")]
    [InlineData(true, "Return", "⏎Return")]
    [InlineData(true, "PageDown", "⇟Page Down")]
    [InlineData(false, "Meta+Right", "⊞Win|→")]
    [InlineData(false, "Alt+Tab", "Alt|⇥Tab")]
    [InlineData(false, "Enter", "↵Enter")]
    [InlineData(false, "Apps", "☰Menu")]
    public void KeycapsUsePlatformSymbolsIncludingTheFinalKey(bool mac, string gesture, string expected)
    {
        Assert.Equal(expected.Split('|'), ShortcutGestureFormatter.GetKeycaps(gesture, mac));
    }

    [Theory]
    [InlineData(true, "RightMeta+LeftMeta", "⌘cmd")]
    [InlineData(false, "LeftMeta+RightMeta", "⊞Win")]
    [InlineData(true, "LeftCtrl+RightCtrl", "⌃control")]
    [InlineData(false, "LeftCtrl+RightCtrl", "Ctrl")]
    [InlineData(true, "LeftAlt+RightAlt", "⌥option")]
    [InlineData(false, "LeftAlt+RightAlt", "Alt")]
    [InlineData(true, "LeftShift+RightShift", "⇧shift")]
    [InlineData(false, "LeftShift+RightShift", "⇧Shift")]
    public void BothSidesOfAPairUseTheSamePlatformSymbol(bool mac, string gesture, string label)
    {
        var keycaps = ShortcutGestureFormatter.GetKeycaps(gesture, mac);
        Assert.Equal(2, keycaps.Count);
        Assert.NotEqual(keycaps[0], keycaps[1]);
        Assert.All(keycaps, keycap => Assert.EndsWith(label, keycap, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "CmdOrCtrl+Shift+S", "Cmd|Shift|S")]
    [InlineData(false, "CmdOrCtrl+Shift+S", "Ctrl|Shift|S")]
    [InlineData(true, "Control+K", "Ctrl|K")]
    [InlineData(false, "Meta+K", "Win|K")]
    [InlineData(true, "CmdOrCtrl+Control+Alt+Shift+K", "Cmd|Ctrl|Alt|Shift|K")]
    [InlineData(false, "shift+ctrl+s", "Ctrl|Shift|S")]
    [InlineData(true, "CmdOrCtrl+OemComma", "Cmd|,")]
    [InlineData(false, "Control++", "Ctrl|+")]
    [InlineData(false, "D0", "0")]
    [InlineData(true, "D9", "9")]
    [InlineData(true, "Shift+Return", "Shift|Enter")]
    [InlineData(false, "Back", "Backspace")]
    [InlineData(true, "Escape", "Esc")]
    [InlineData(false, "Space", "Space")]
    public void LabelsResolveThePlatformAndPreservePhysicalModifierMeaning(bool mac, string gesture, string expected)
    {
        var labels = ShortcutGestureFormatter.GetKeyLabels(gesture, mac);
        Assert.Equal(expected.Split('|'), labels);
        Assert.Equal(string.Join('+', labels), ShortcutGestureFormatter.Format(gesture, mac));
        Assert.DoesNotContain("CmdOrCtrl", labels);
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(false, " ")]
    public void DisabledBindingsHaveNoKeyLabels(bool mac, string gesture)
    {
        Assert.Empty(ShortcutGestureFormatter.GetKeyLabels(gesture, mac));
        Assert.Equal(string.Empty, ShortcutGestureFormatter.Format(gesture, mac));
    }

    [Fact]
    public void InvalidDraftsRemainTheResponsibilityOfTheDisplayControl()
    {
        Assert.Throws<InvalidDataException>(() => ShortcutGestureFormatter.GetKeyLabels("Control+"));
    }
}
