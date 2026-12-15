using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.Startup;
using Avalonia.Controls;

namespace AegiNext.Desktop.Ui.Tests;

internal sealed class PresetDeletionTestHost : IDisposable
{
    private readonly EffectLibraryWindowCoordinator library;

    internal PresetDeletionTestHost(DesktopApplicationContext context, PresetDeletionDialogStub dialogs)
    {
        library = new(context, _ => dialogs);
    }

    internal EffectLibraryWindow? Window => library.Window;
    internal Task DisposalCompletion => library.DisposalCompletion;
    internal Task DeletionCompletion => Task.WhenAll(library.DeletionCompletion, library.ExportCompletion);

    internal Task OpenAsync(Window owner, PresetDeletionTestPage page)
    {
        return library.OpenAsync(owner, page: page switch
        {
            PresetDeletionTestPage.STYLES => EffectLibraryPage.STYLES,
            PresetDeletionTestPage.EXPORT_PRESETS => EffectLibraryPage.EXPORT_PRESETS,
            _ => EffectLibraryPage.EFFECTS
        });
    }

    public void Dispose()
    {
        library.Dispose();
    }
}
