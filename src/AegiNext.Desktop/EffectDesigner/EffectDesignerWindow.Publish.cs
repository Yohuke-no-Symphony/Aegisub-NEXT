using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private Button? publish;
    private Task recover = Task.CompletedTask;

    partial void AddPublishAction(StackPanel actions)
    {
        publish = ActionButton(L("Publish"), () => _ = Guard(PublishAsync));
        publish.Name = "PublishDesign";
        publish.Classes.Add("accent");
        actions.Children.Add(publish);
        PublicationStatus();
    }

    private void PublicationStatus()
    {
        if (publish == null)
        {
            return;
        }
        publish.IsEnabled = Session.CanRun && !string.IsNullOrWhiteSpace(Work.Name);
        try
        {
            var unchanged = Session.CanRun && Work.PresetId.HasValue && Work.Name.Trim() == Work.PublishedName &&
                EffectDesignPublisher.GetSource(Work) == Work.PublishedSource;
            publish.Content = L(unchanged ? "Published" : "Publish");
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or InvalidOperationException)
        {
            publish.IsEnabled = false;
            Session.Notify(ex.Message);
        }
    }

    private async Task RecoverPublicationsAsync()
    {
        try
        {
            await context.Initialization;
            if (!closed && Directory.Exists(Session.Store.DirectoryPath))
            {
                await context.RunEffectOperationAsync(async () =>
                {
                    await EffectDesignPublisher.RecoverAsync(Session.Store, context.EffectLibrary);
                }, reportError: false);
            }
        }
        catch (Exception ex)
        {
            Session.Notify(L("Receipt") + " " + ex.Message);
        }
    }

    private async Task PublishAsync()
    {
        await recover;
        if (!Session.CanRun || !await Session.FlushAsync(true))
        {
            return;
        }
        var document = Work;
        var asNew = false;
        await context.EffectLibrary.RefreshAsync();
        if (document.PresetId is { } id)
        {
            var preset = context.EffectLibrary.Snapshot.Effects.Presets.FirstOrDefault(p => p.Id == id);
            if (preset == null || preset.Name != document.PublishedName || preset.Source != document.PublishedSource)
            {
                var panel = new StackPanel { Spacing = 8 };
                var dialog = Dialog(L("ChangedPreset"), panel, 780, 530);
                panel.Children.Add(Heading(L("ChangedPreset")));
                var columns = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 10 };
                var current = new TextBox { IsReadOnly = true, Text = preset?.Source ?? L("Deleted"), MaxHeight = 330, TextWrapping = TextWrapping.Wrap };
                var next = new TextBox { IsReadOnly = true, Text = EffectDesignPublisher.GetSource(document), MaxHeight = 330, TextWrapping = TextWrapping.Wrap };
                columns.Children.Add(current);
                Grid.SetColumn(next, 1);
                columns.Children.Add(next);
                panel.Children.Add(Heading((preset?.Name ?? L("Deleted")) + "   /   " + document.Name));
                panel.Children.Add(columns);
                panel.Children.Add(ActionButton(L("PublishAsNew"), () => dialog.Close(true)));
                if (!await dialog.ShowDialog<bool>(this))
                {
                    return;
                }
                asNew = true;
            }
        }
        var surface = (Control)Content!;
        surface.IsEnabled = false;
        try
        {
            if (document.Nodes != Work.Nodes || document.Revision != Work.Revision || document.Name != Work.Name)
            {
                Session.Notify(L("CompareAgain"));
                return;
            }
            EffectDesignDocument? result = null;
            await context.RunEffectOperationAsync(async () =>
            {
                result = asNew
                    ? await EffectDesignPublisher.PublishAsNewAsync(Session.Store, context.EffectLibrary, document)
                    : await EffectDesignPublisher.PublishAsync(Session.Store, context.EffectLibrary, document);
            }, reportError: false);
            if (result != null)
            {
                Session.AcceptReceipt(result);
                PublicationStatus();
                Session.Notify(L("Published") + " · " + result.PublishedName);
            }
        }
        catch (EffectDesignReceiptException ex)
        {
            Session.Notify(L("Receipt") + " " + ex.Message);
        }
        finally
        {
            surface.IsEnabled = true;
        }
    }
}
