using AegiNext.Application.Presets;
using AegiNext.Desktop.EffectLibrary.Transfer;
using Avalonia.Threading;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WindowWorkbenchDialogService
{
    /// <summary>Use the saved snapshot to select the material to be exported. The file selection is part of the export dialog box. Return to the previous state to cancel the current export process.</summary>
    public async Task<bool> ShowEffectLibraryExportAsync(EffectLibrarySnapshot snapshot,
        Func<EffectLibraryExportRequest, IWorkbenchDialogService, CancellationToken, Task<bool>> exportAsync,
        CancellationToken cancellationToken = default, VoiceExportSelection? selection = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(exportAsync);
        cancellationToken.ThrowIfCancellationRequested();
        IWorkbenchDialogService? scopedDialogs = null;
        await using var model = new EffectLibraryExportDialogViewModel(snapshot,
            (request, token) => exportAsync(request, scopedDialogs!, token), cancellationToken, selection);
        var dialog = new EffectLibraryExportDialog(model, registerWindow);
        scopedDialogs = new WindowWorkbenchDialogService(dialog, storageProvider, registerWindow);
        try
        {
            registerWindow?.Invoke(dialog);
            var answer = dialog.ShowDialog<bool>(ownerProvider());
            using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(dialog.CloseImmediately));
            return await answer;
        }
        finally
        {
            dialog.CloseImmediately();
            try
            {
                await model.Completion;
            }
            finally
            {
                await model.DisposeAsync();
            }
        }
    }
}
