using AegiNext.Application.Tasks;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using Avalonia.Platform.Storage;

namespace AegiNext.Desktop.Settings.UserData;

internal static class UserDataSettingsCoordinator
{
    internal static void Attach(DesktopApplicationContext owner, SettingsWindow window)
    {
        var model = window.ViewModel.UserData;
        var directory = owner.PreferencesStore.DirectoryPath;
        model.LaunchDirectoryAsync = folder => window.Launcher.LaunchDirectoryInfoAsync(folder);
        model.Attach(directory, token => SubmitAsync(new UserDataScanTask(directory), token), ConfirmAndClearAsync);

        async Task<(long DeletedBytes, int FailedCount)?> ConfirmAndClearAsync(CancellationToken token)
        {
            var result = await ShowMessageBox.Common(new()
            {
                Owner = window,
                RegisterWindow = window.RegisterOperationDialog,
                TitleProvider = () => Localization.Get("Settings.UserDataConfirmTitle"),
                MessageProvider = () => Localization.Format("Settings.UserDataConfirmMessage", model.CacheSize),
                OkButtonTextProvider = () => Localization.Get("Settings.UserDataClear"),
                IconKind = MessageBoxIcon.WARN,
                ShowCancel = true,
                DefaultAction = MessageBoxAction.CANCEL,
                CancellationToken = token
            });
            if (!result.IsConfirmed)
            {
                return null;
            }
            return await SubmitAsync(new UserDataCacheCleanupTask(directory, owner.FontNamePreviews), token);
        }

        async Task<T> SubmitAsync<T>(AegiTask<T> task, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var handle = owner.Tasks.Submit(task);
            using var registration = token.Register(() => handle.RequestCancel());
            return await handle.Completion;
        }
    }
}
