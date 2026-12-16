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

        async Task<(long DeletedBytes, int FailedCount)?> ConfirmAndClearAsync(UserDataCacheKind kind,
            UserDataUsageSnapshot snapshot, CancellationToken token)
        {
            var result = await ShowMessageBox.Common(new()
            {
                Owner = window,
                RegisterWindow = window.RegisterOperationDialog,
                TitleProvider = () => Localization.Get(kind switch
                {
                    UserDataCacheKind.FONT_PREVIEWS => "Settings.UserDataConfirmFonts",
                    UserDataCacheKind.SPEAKER_EMBEDDINGS => "Settings.UserDataConfirmSpeakers",
                    _ => "Settings.UserDataConfirmTitle"
                }),
                MessageProvider = () => Localization.Format("Settings.UserDataConfirmMessage",
                    FileSizeFormatter.Format(snapshot.Cache(kind).Bytes)),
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
            return await SubmitAsync(new UserDataCacheCleanupTask(directory, owner.FontNamePreviews, owner.SpeakerEmbeddings,
                kind, snapshot), token);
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
