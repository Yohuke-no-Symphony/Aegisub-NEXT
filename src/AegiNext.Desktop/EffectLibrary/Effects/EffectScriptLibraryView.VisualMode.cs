using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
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
        this.FindControl<Grid>("EditingModes")!.IsVisible = true;
        SizeChanged += (_, _) => UpdateVisualLayout();
        this.FindControl<Grid>("EditingModes")!.SizeChanged += (_, _) => UpdateVisualLayout();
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

    private void RenameEffectClick(object? sender, RoutedEventArgs args)
    {
        if (model is { IsVisualMode: true, CanEdit: true } && designer != null)
        {
            designer.Rename();
        }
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
        var compact = model?.IsVisualMode == true && this.FindControl<Grid>("EditingModes")!.Bounds.Width < 700;
        Grid.SetColumn(host, compact ? 0 : 2);
        Grid.SetColumnSpan(host, compact ? 3 : 1);
        this.FindControl<LibraryBrowser>("Browser")!.IsVisible = !compact;
        this.FindControl<GridSplitter>("ScriptListSplitter")!.IsVisible = !compact;
    }

    private Task DisposeDesigner()
    {
        if (designer is null)
        {
            return Task.CompletedTask;
        }

        designer.Session.Validated -= OnDesignerValidated;
        this.FindControl<ContentControl>("VisualHost")!.Content = null;
        designer.Dispose();
        return designer.DisposalCompletion;
    }
}
