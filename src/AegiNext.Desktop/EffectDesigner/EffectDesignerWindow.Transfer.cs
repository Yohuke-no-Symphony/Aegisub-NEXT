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

using AegiNext.Application.Presets;
using Avalonia.Platform.Storage;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private static FilePickerFileType FileType(string key, string extension) =>
        new(L(key)) { Patterns = ["*." + extension] };

    partial void AddFileActions(StackPanel actions)
    {
        var menu = new ContextMenu();
        void Option(string title, Func<Task> run)
        {
            var option = new MenuItem { Header = L(title) };
            option.Click += (_, _) => _ = Guard(run);
            menu.Items.Add(option);
        }
        Option("Import", ImportAsync);
        Option("Package", () => ExportAsync("Package", "aegidesign"));
        Option("Script", () => ExportAsync("Script", "aegifx"));
        Option("BlockFile", () => ExportAsync("BlockFile", "aegiblock"));
        var button = new Button { Content = L("Files"), Classes = { "designer" }, Name = "TransferDesign" };
        button.Click += (_, _) => menu.Open(button);
        actions.Children.Add(button);
    }

    private async Task ExportAsync(string title, string extension)
    {
        var doc = Work;
        var pin = doc.Versions.FirstOrDefault(v => v.VersionId == Session.Selected?.VersionId);
        if (extension == "aegifx" && !Session.CanRun)
        {
            Session.Notify(L("DraftIssue"));
            return;
        }
        if (extension == "aegiblock" && pin == null)
        {
            Session.Notify(L("ChooseVersion"));
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = L(title),
            DefaultExtension = extension,
            SuggestedFileName = (extension == "aegiblock" ? pin!.Name : doc.Name) + "." + extension,
            FileTypeChoices = [FileType(title, extension)],
            ShowOverwritePrompt = true
        });
        if (file?.TryGetLocalPath() is not { } destination)
        {
            return;
        }
        context.LibraryPaths.RequireExternalExportPath(destination);
        switch (extension)
        {
            case "aegidesign":
                await EffectDesignPackage.WriteAsync(destination, doc);
                break;
            case "aegiblock":
                await EffectDesignPackage.WriteBlockAsync(destination, pin!, doc.Versions);
                break;
            case "aegifx":
                var source = EffectDesignScript.Export(doc.Nodes);
                var id = EffectScriptParser.Parse(source).Id;
                if (doc.PresetId.HasValue || BuiltinEffectScripts.Templates.Any(t => t.Script.Id == id))
                {
                    source = EffectDesignPublisher.GetSource(doc);
                }
                await EffectScriptPresetStore.WriteScriptAsync(source, destination);
                break;
        }
        Session.Notify(L("Exported") + " · " + Path.GetFileName(destination));
    }

    private async Task ImportAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = L("Import"),
            FileTypeFilter = [new FilePickerFileType(L("Files")) { Patterns = ["*.aegidesign", "*.aegifx", "*.aegiblock"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path)
        {
            return;
        }
        if (Path.GetExtension(path).Equals(".aegiblock", StringComparison.OrdinalIgnoreCase))
        {
            var block = await EffectDesignPackage.ReadBlockAsync(path);
            var form = new StackPanel { Spacing = 8 };
            var window = Dialog(L("Collect"), form, 530, 420);
            form.Children.Add(Heading(VersionLabel(block.Root)));
            form.Children.Add(new TextBlock
            {
                Text = EffectDesignScript.ExportUnchecked(block.Root.Nodes), TextWrapping = TextWrapping.Wrap
            });
            form.Children.Add(ActionButton(L("Collect"), () => window.Close(true)));
            if (await window.ShowDialog<bool>(this))
            {
                var added = await Session.Store.AddVersionAsync(block.Root, block.Versions);
                await ReloadLibrary();
                Session.Notify(VersionLabel(added));
            }
            return;
        }

        EffectDesignDocument imported;
        var collect = new List<(CheckBox Check, BlockVersion Definition)>();
        if (Path.GetExtension(path).Equals(".aegifx", StringComparison.OrdinalIgnoreCase))
        {
            var template = await EffectScriptPresetStore.ReadScriptAsync(path);
            imported = EffectDesignerSession.NewWork(template.Source, Path.GetFileNameWithoutExtension(path));
        }
        else
        {
            imported = await Session.Store.ResolveVersionsAsync(await EffectDesignPackage.ReadAsync(path));
            var form = new StackPanel { Spacing = 8 };
            var window = Dialog(L("Import"), form, 530, 440);
            form.Children.Add(Heading(imported.Name));
            if (imported.Versions.Length > 0)
            {
                form.Children.Add(Heading(L("Optional")));
            }
            foreach (var version in imported.Versions)
            {
                var already = library.Any(v => v.VersionId == version.VersionId);
                var branch = library.Any(v => v.BlockId == version.BlockId && v.Version == version.Version && v.BranchId != version.BranchId);
                var item = new CheckBox
                {
                    Content = VersionLabel(version) + (branch ? " · " + L("Branch") : ""),
                    IsChecked = already, IsEnabled = !already
                };
                collect.Add((item, version));
                form.Children.Add(item);
            }
            form.Children.Add(ActionButton(L("OpenCopy"), () => window.Close(true)));
            if (!await window.ShowDialog<bool>(this))
            {
                return;
            }
        }
        if (!await Session.FlushAsync())
        {
            return;
        }
        var saved = await Session.Store.SaveAsync(imported);
        OpenDocument(saved);
        foreach (var (check, definition) in collect.Where(x => x.Check.IsEnabled && x.Check.IsChecked == true))
        {
            await Session.Store.AddVersionAsync(definition, imported.Versions);
        }
        await ReloadLibrary();
        Refresh();
    }
}
