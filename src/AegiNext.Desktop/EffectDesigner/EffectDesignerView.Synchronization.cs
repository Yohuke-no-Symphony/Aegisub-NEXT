using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    internal async Task<bool> ConfirmLeaveAsync()
    {
        if (await FlushAsync())
        {
            return true;
        }
        if (!Session.Dirty)
        {
            return false;
        }
        return await ConfirmDiscardAsync();
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        var answer = await ShowMessageBox.Common(new()
        {
            Owner = HostWindow,
            TitleProvider = () => L("Works"),
            MessageProvider = () => L("DiscardChanges"),
            DetailProvider = () => Session.Status ?? "",
            OkButtonTextProvider = () => Localization.Get("Workbench.Discard"),
            ShowCancel = true,
            DefaultAction = MessageBoxAction.CANCEL
        });
        return answer.IsConfirmed;
    }

    private void LibraryChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => LibraryChanged(sender, e));
            return;
        }
        if (closed)
        {
            return;
        }
        LoadLibrary();
        if (Embedded || Session.Saving || Session.SavedPreset is not { } saved)
        {
            return;
        }
        var current = context.EffectLibrary.Snapshot.Effects.Presets.FirstOrDefault(item => item.Id == saved.Id);
        if (current == saved)
        {
            return;
        }
        if (finishInput != null || Session.Dirty)
        {
            Session.Notify(L("ChangedPreset"));
            return;
        }
        if (current == null)
        {
            OpenDocument(Session.AsPersonalCopy(EffectDesignerSession.NewWork()));
            Session.Notify(L("Deleted"));
            return;
        }
        OpenDocument(EffectDesignerSession.FromPreset(current), current);
    }
}
