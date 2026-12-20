using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace AegiNext.Desktop.Menus;

internal sealed class WorkbenchApplicationMenu : IDisposable
{
    private readonly WorkbenchMenuCatalog catalog;
    private readonly NativeMenu menu;
    private readonly NativeMenuItem settings;
    private readonly NativeMenuItem effectLibrary;
    private readonly WorkbenchMenuGroup effectLibraryDefinition;
    private readonly Dictionary<WorkbenchCommand, NativeMenuItem> libraryItems = [];

    internal WorkbenchApplicationMenu(Avalonia.Application application, WorkbenchMenuCatalog catalog,
        Func<string, Bitmap> iconProvider)
    {
        this.catalog = catalog;
        menu = NativeMenu.GetMenu(application) ?? new NativeMenu();
        if (NativeMenu.GetMenu(application) is null)
        {
            NativeMenu.SetMenu(application, menu);
        }

        settings = new() { Command = catalog.GetCommand(WorkbenchCommand.OPEN_SETTINGS) };
        menu.Items.Insert(0, settings);
        var libraryMenu = new NativeMenu();
        effectLibraryDefinition = WorkbenchMenuCatalog.Groups.Single(group => group.Key == "Edit").Children.Single(group => group.Key == "EffectLibrary");
        foreach (var command in effectLibraryDefinition.Commands.OfType<WorkbenchCommand>())
        {
            var item = new NativeMenuItem { Command = catalog.GetCommand(command) };
            libraryItems.Add(command, item);
            libraryMenu.Items.Add(item);
        }
        effectLibrary = new() { Menu = libraryMenu, Icon = iconProvider(effectLibraryDefinition.IconKey!) };
        menu.Items.Insert(1, effectLibrary);
        catalog.Changed += OnCatalogChanged;
        Refresh();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        catalog.Changed -= OnCatalogChanged;
        settings.Command = null;
        foreach (var item in libraryItems.Values)
        {
            item.Command = null;
        }

        menu.Items.Remove(settings);
        menu.Items.Remove(effectLibrary);
    }

    private void OnCatalogChanged(object? sender, EventArgs e)
    {
        Refresh();
    }

    private void Refresh()
    {
        settings.Header = WithModifierPair(Localization.Get("Settings." + WorkbenchCommand.OPEN_SETTINGS), WorkbenchCommand.OPEN_SETTINGS);
        settings.Gesture = catalog.GetGesture(WorkbenchCommand.OPEN_SETTINGS);
        effectLibrary.Header = Localization.Get(effectLibraryDefinition.LabelKey);
        foreach (var entry in libraryItems)
        {
            entry.Value.Header = WithModifierPair(WorkbenchMenuCatalog.GetLabel(entry.Key), entry.Key);
            entry.Value.Gesture = catalog.GetGesture(entry.Key);
        }
    }

    private string WithModifierPair(string label, WorkbenchCommand command)
    {
        var modifierPair = catalog.GetModifierPairLabel(command);
        return modifierPair.Length == 0 ? label : label + "    " + modifierPair;
    }
}
