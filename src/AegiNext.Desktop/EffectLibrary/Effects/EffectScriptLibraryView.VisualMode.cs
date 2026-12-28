using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AegiNext.Desktop.EffectLibrary.Effects;

public sealed partial class EffectScriptLibraryView
{
    private Func<EffectScriptLibraryViewModel, EffectDesignerView>? createDesigner;
    private EffectDesignerView? designer;
    private Guid? visualDraftId;
    private string originalSource = string.Empty;
    private string visualSource = string.Empty;

    internal void ConfigureDesigner(DesktopApplicationContext context, WorkbenchSession? session)
    {
        createDesigner = current => new(context, session, scriptEditor: current);
        this.FindControl<Panel>("ScriptHeading")!.IsVisible = true;
        this.FindControl<Grid>("ScriptWorkspace")!.SizeChanged += (_, _) => UpdateVisualLayout();
        this.FindControl<LibraryBrowser>("Browser")!.SizeChanged += (_, _) => UpdateVisualLayout();
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape && this.FindControl<Border>("ScriptListBackdrop")!.IsVisible)
            {
                CloseScriptList();
                args.Handled = true;
            }
        };
    }

    private void ShowDesigner(object? sender, RoutedEventArgs args)
    {
        if (model is not { CanEdit: true, IsVisualMode: false, Draft: { } draft } current ||
            createDesigner is null || !current.ValidateDraft(false))
        {
            return;
        }

        if (designer is null || visualDraftId != draft.Id || visualSource != current.Source ||
            designer.Session.Document.Name != current.Name)
        {
            OpenVisualDraft(current, draft);
        }
        current.IsVisualMode = true;
    }

    private void ReloadVisualDraft()
    {
        if (model is { IsVisualMode: true, Draft: { } draft } current)
        {
            if (draft.Id != visualDraftId && this.FindControl<Border>("ScriptListBackdrop")!.IsVisible)
            {
                CloseScriptList();
            }
            OpenVisualDraft(current, draft);
        }
    }

    private void OpenVisualDraft(EffectScriptLibraryViewModel current, EffectScriptPreset draft)
    {
        visualDraftId = null;
        if (designer is null)
        {
            designer = createDesigner!(current);
            designer.Session.Validated += OnDesignerValidated;
            designer.ScriptListButton.Click += OpenScriptList;
        }
        else
        {
            designer.OpenDocument(EffectDesignerSession.FromPreset(draft));
        }
        visualDraftId = draft.Id;
        visualSource = originalSource = current.Source;
    }

    private async void ShowScript(object? sender, RoutedEventArgs args)
    {
        if (model is { IsVisualMode: true } current && await FlushVisualAsync() && model == current && current.CanShowScript())
        {
            current.IsVisualMode = false;
        }
    }

    private void FinishVisualInput()
    {
        if (model?.IsVisualMode == true)
        {
            designer?.FinishInput();
        }
    }

    private Task<bool> FlushVisualAsync() => designer?.FlushAsync() ?? Task.FromResult(true);

    private void OnDesignerValidated()
    {
        if (model is not { IsVisualMode: true, IsReadOnly: false } current || current.Draft?.Id != visualDraftId ||
            designer?.Session is not { } session)
        {
            return;
        }

        current.Name = session.Document.Name;
        var incomplete = !session.CanRun && !session.NeedsAction;
        current.SetVisualDraftIncomplete(incomplete);
        if (incomplete)
        {
            return;
        }

        var exported = session.ValidSource ?? EffectDesignScript.Export(session.Document.Nodes);
        visualSource = EffectDesignScript.PreserveFormatting(originalSource, exported);
        current.Source = visualSource;
    }

    private void OpenScriptList(object? sender, RoutedEventArgs args)
    {
        var browser = this.FindControl<LibraryBrowser>("Browser")!;
        this.FindControl<Border>("ScriptListBackdrop")!.IsVisible = true;
        browser.IsVisible = true;
        browser.FindControl<TextBox>("ResourceSearch")!.Focus();
    }

    private void DismissScriptList(object? sender, PointerPressedEventArgs args)
    {
        CloseScriptList();
        args.Handled = true;
    }

    private void CloseScriptList()
    {
        this.FindControl<Border>("ScriptListBackdrop")!.IsVisible = false;
        this.FindControl<LibraryBrowser>("Browser")!.IsVisible = false;
        designer!.ScriptListButton.Focus();
    }

    private void UpdateVisualHost()
    {
        if (designer is null)
        {
            return;
        }
        var active = model?.IsVisualMode == true && IsVisible;
        if (!active && designer.Session.HasError)
        {
            visualDraftId = null;
        }
        var modes = this.FindControl<Grid>("EditingModes")!;
        var heading = active ? designer.PaletteHeading : this.FindControl<Panel>("ScriptHeading")!;
        if (modes.Parent != heading)
        {
            ((Panel)modes.Parent!).Children.Remove(modes);
            heading.Children.Add(modes);
        }
        this.FindControl<ContentControl>("VisualHost")!.Content = active ? designer : null;
        UpdateVisualLayout();
    }

    private void UpdateVisualLayout()
    {
        if (designer is null)
        {
            return;
        }
        var host = this.FindControl<ContentControl>("VisualHost")!;
        var workspace = this.FindControl<Grid>("ScriptWorkspace")!;
        var columns = workspace.ColumnDefinitions;
        var editorWidth = workspace.Bounds.Width - columns[0].ActualWidth - columns[1].ActualWidth;
        var compact = host.Content is not null && editorWidth < 790;
        designer.ScriptListButton.IsVisible = compact;
        Grid.SetColumn(host, compact ? 0 : 2);
        Grid.SetColumnSpan(host, compact ? 3 : 1);
        var backdrop = this.FindControl<Border>("ScriptListBackdrop")!;
        if (!compact)
        {
            backdrop.IsVisible = false;
        }
        this.FindControl<LibraryBrowser>("Browser")!.IsVisible = !compact || backdrop.IsVisible;
        this.FindControl<GridSplitter>("ScriptListSplitter")!.IsVisible = !compact;
    }

    private Task DisposeDesigner()
    {
        if (designer is null)
        {
            return Task.CompletedTask;
        }

        designer.Session.Validated -= OnDesignerValidated;
        designer.ScriptListButton.Click -= OpenScriptList;
        this.FindControl<ContentControl>("VisualHost")!.Content = null;
        designer.Dispose();
        return designer.DisposalCompletion;
    }
}
