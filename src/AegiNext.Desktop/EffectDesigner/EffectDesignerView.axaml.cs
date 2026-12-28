using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView : UserControl, IDisposable
{
    private readonly DesktopApplicationContext context;
    private readonly WorkbenchSession? workbench;
    private readonly BlockCanvas canvas;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly Stack<(Guid Id, (double Zoom, Vector Pan, bool Fit) View)> path = new();
    private bool updating;
    private bool closed = true;
    private bool busy;
    private Task<bool>? currentAction;
    private Guid? Root => path.TryPeek(out var step) ? step.Id : null;
    private readonly EffectScriptLibraryViewModel? scriptEditor;
    private bool Embedded => scriptEditor != null;
    internal Window HostWindow => TopLevel.GetTopLevel(this) as Window
        ?? throw new InvalidOperationException("The effect designer must be attached to a window.");
    internal EffectDesignerSession Session { get; }
    internal WindowTitleBar TitleBar { get; }
    internal Panel PaletteHeading => Part<Panel>("PaletteHeading");
    internal Button ScriptListButton => Part<Button>("ShowScriptList");
    internal Task DisposalCompletion { get; private set; } = Task.CompletedTask;
    private EffectDesignDocument Work => Session.Document;
    private T Part<T>(string name) where T : Control => this.FindControl<T>(name)!;
    private static string L(string key) => Localization.Get("EffectDesigner." + key);

    public EffectDesignerView(DesktopApplicationContext context, WorkbenchSession? session, string? source = null,
        string? name = null, EffectScriptLibraryViewModel? scriptEditor = null)
    {
        this.context = context;
        workbench = session;
        this.scriptEditor = scriptEditor;
        var document = scriptEditor?.Draft is { } draft
            ? EffectDesignerSession.FromPreset(draft)
            : EffectDesignerSession.NewWork(source, name);
        Session = new(document, context, Embedded);
        DataContext = Session;
        AvaloniaXamlLoader.Load(this);
        TitleBar = Part<WindowTitleBar>("DesignerBar");
        canvas = Part<BlockCanvas>("Blocks");
        if (Embedded)
        {
            ConfigureEmbeddedLayout();
        }
        canvas.Pick += Select;
        canvas.EditField += OpenField;
        canvas.Toggle += Toggle;
        canvas.Enter += Enter;
        canvas.DropBlock += (node, slot) => Place(node, slot);
        canvas.AddHere += AddHere;
        canvas.ViewChanged += () => Part<Button>("Scale").Content = canvas.Percent + "%";
        Part<TextBox>("Search").TextChanged += (_, _) => Palette();
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await Session.FlushAsync();
        };
        AddHandler(KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        Loaded += ActivateEditor;
        DetachedFromVisualTree += DetachEditor;
    }

    private void ConfigureEmbeddedLayout()
    {
        TitleBar.IsVisible = false;
        PaletteHeading.Children.Clear();
        PaletteHeading.DataContext = scriptEditor;
        var name = Part<Button>("RenameWork");
        TitleBar.CenterContent = null;
        name.Classes.Add("script-source");
        name.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        name.Padding = new Thickness(4, 2);
        Part<Panel>("CanvasHeading").Children.Add(name);
        var history = Part<StackPanel>("HistoryActions");
        Part<StackPanel>("DocumentActions").Children.Remove(history);
        Part<StackPanel>("CanvasActions").Children.Insert(0, history);
        var layout = Part<Grid>("DesignerLayout");
        layout.Children.Remove(TitleBar);
        layout.Children.Remove(Part<Border>("DesignerDivider"));

        var columns = Part<Grid>("DesignerWorkspace").ColumnDefinitions;
        columns[0].MinWidth = 110;
        columns[0].Width = new GridLength(145);
        columns[2].MinWidth = 350;
        columns[2].Width = new GridLength(3, GridUnitType.Star);
        columns[4].MinWidth = 230;
        columns[4].Width = new GridLength(285);
        var palette = Part<Border>("PaletteSurface");
        palette.Padding = new Thickness(6);
        palette.Classes.Add("compact-palette");
        Part<StackPanel>("Inspector").Margin = new Thickness(6);
        var previewRow = Part<Grid>("InspectorPane").RowDefinitions[0];
        previewRow.MinHeight = 205;
        previewRow.Height = new GridLength(285);
        SizeChanged += (_, args) =>
        {
            if (columns[4].Width.Value is 250 or 285)
            {
                columns[4].Width = new GridLength(ScriptListButton.IsVisible ? 250 : 285);
            }
            if (previewRow.Height.Value is 205 or 285)
            {
                previewRow.Height = new GridLength(args.NewSize.Height < 640 ? 205 : 285);
            }
        };
    }

    private void ActivateEditor(object? sender, RoutedEventArgs e)
    {
        if (!closed)
        {
            return;
        }
        closed = false;
        Session.Changed += Schedule;
        Session.Validated += Present;
        Localization.LanguageChanged += RefreshLanguage;
        context.PreferencesChanged += ApplyCanvasPreferences;
        ApplyCanvasPreferences(null, EventArgs.Empty);
        InitializePreview(workbench);
        RefreshLanguage(null, EventArgs.Empty);
        Present();
        LoadLibrary();
        context.EffectsChanged += LibraryChanged;
        if (Session.Dirty)
        {
            Schedule();
        }
    }

    private void ApplyCanvasPreferences(object? sender, EventArgs args) =>
        canvas.ApplyAppearance(context.Preferences.EffectCanvas);

    private void DetachEditor(object? sender, VisualTreeAttachmentEventArgs e) => DeactivateEditor();

    private void DeactivateEditor()
    {
        if (closed)
        {
            return;
        }
        FinishInput();
        closed = true;
        timer.Stop();
        canvas.Cancel();
        context.EffectsChanged -= LibraryChanged;
        context.PreferencesChanged -= ApplyCanvasPreferences;
        Localization.LanguageChanged -= RefreshLanguage;
        Session.Changed -= Schedule;
        Session.Validated -= Present;
        ClosePreview();
    }

    public void Dispose()
    {
        Loaded -= ActivateEditor;
        DetachedFromVisualTree -= DetachEditor;
        DeactivateEditor();
    }

    partial void InitializePreview(WorkbenchSession? session);
    partial void ClosePreview();
    partial void RenderSource(string source);
    partial void AddFormulaControls(EffectDesignNode node, StackPanel inspector);
    partial void AddLibraryControls(StackPanel panel, string query);
    partial void AddBlockInputs(EffectDesignNode node, StackPanel inspector);
    partial void LoadLibrary();

    private void RefreshLanguage(object? sender, EventArgs args)
    {
        Session.RefreshLabels();
        Palette();
        Refresh();
    }

    private void Schedule()
    {
        timer.Stop();
        if (!Embedded && Session.Dirty && !closed)
        {
            timer.Start();
        }
        Session.RefreshLabels();
    }

    private void Present()
    {
        canvas.Show(Work, Root, Session.Problem);
        if (Session.CanRun && Session.ValidSource is { } source)
        {
            RenderSource(source);
        }
        else if (Session.ValidSource == null)
        {
            preview?.ClearSource(Session.NeedsAction);
        }
    }

    internal void FinishInput() => finishInput?.Invoke(true);

    internal async Task<bool> FlushAsync()
    {
        FinishInput();
        timer.Stop();
        if (currentAction is { } running && !await running)
        {
            return false;
        }
        return await Session.FlushAsync();
    }

    private async Task Guard(Func<Task> action)
    {
        if (busy)
        {
            return;
        }
        busy = true;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        currentAction = completion.Task;
        try
        {
            await action();
            completion.TrySetResult(true);
        }
        catch (Exception ex)
        {
            Session.Notify(ex.Message);
            completion.TrySetResult(false);
        }
        finally
        {
            currentAction = null;
            busy = false;
        }
    }

    private void Refresh(bool reveal = false)
    {
        updating = true;
        try
        {
            while (Root is { } root && Work.Nodes.Walk().All(n => n.Id != root))
            {
                path.Pop();
            }
            var crumbs = Part<StackPanel>("Breadcrumbs");
            crumbs.Children.Clear();
            if (Embedded)
            {
                Part<Button>("RenameWork").IsVisible = Root is null;
                Part<ScrollViewer>("CrumbScroll").IsVisible = Root is not null;
            }
            if (!Embedded || Root is not null)
            {
                crumbs.Children.Add(ActionButton(L("Canvas"), () => Back(0)));
            }
            var index = 0;
            foreach (var step in path.Reverse())
            {
                var node = Work.Nodes.Walk().FirstOrDefault(n => n.Id == step.Id);
                var depth = ++index;
                crumbs.Children.Add(ActionButton("› " + node?.Text, () => Back(depth)));
            }
            Part<ScrollViewer>("CrumbScroll").ScrollToEnd();
            canvas.Show(Work, Root, Session.Problem);
            if (reveal)
            {
                canvas.Reveal(Work.SelectedId);
            }
            Inspector();
        }
        finally
        {
            updating = false;
        }
    }

    private void Select(Guid id)
    {
        Session.Select(id);
        Refresh();
        if (Session.Selected is { Kind: "at" } frame && FormulaKeyframe.Read(frame.Text) is { } key &&
            double.TryParse(key.Progress, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var fraction) && fraction is >= 0 and <= 1)
        {
            preview?.SeekFraction(fraction);
        }
    }

    private void Toggle(Guid id)
    {
        Session.Select(id, Work.Collapsed.Contains(id) ? Work.Collapsed.Remove(id) : Work.Collapsed.Add(id));
        Refresh();
    }

    private void Enter(Guid id)
    {
        if (Root == id)
        {
            return;
        }
        path.Push((id, canvas.View));
        Session.Select(id);
        canvas.Center();
        Refresh();
    }

    private void Back(int depth)
    {
        while (path.Count > depth)
        {
            var step = path.Pop();
            Session.Select(step.Id);
            canvas.Restore(step.View);
        }
        Refresh();
    }

    private void Place(EffectDesignNode node, DesignSlot? slot = null)
    {
        if (Session.Drop(node, slot, Root))
        {
            Refresh(true);
        }
    }

    private void Delete()
    {
        Session.Delete();
        Refresh();
    }

    private void Move(int step)
    {
        if (Session.Selected is { } item && Work.Nodes.Locate(item.Id) is { } slot)
        {
            Place(item, slot with { Index = slot.Index + (step < 0 ? -1 : 2) });
        }
    }

    private void WrapClick(object? sender, RoutedEventArgs e) => _ = Guard(WrapAsync);
    private void MoveUp(object? sender, RoutedEventArgs e) => Move(-1);
    private void MoveDown(object? sender, RoutedEventArgs e) => Move(1);
    private void SaveClick(object? sender, RoutedEventArgs e)
    {
        FinishInput();
        _ = Session.FlushAsync(true);
    }
    private void ZoomIn(object? sender, RoutedEventArgs e) => canvas.Zoom(1.15);
    private void ZoomOut(object? sender, RoutedEventArgs e) => canvas.Zoom(1 / 1.15);
    private void Fit(object? sender, RoutedEventArgs e) => canvas.Center();
    private void Undo(object? sender, RoutedEventArgs e) => History(false);
    private void Redo(object? sender, RoutedEventArgs e) => History(true);

    private void History(bool redo)
    {
        if (Session.NavigateHistory(redo))
        {
            Refresh(true);
        }
    }

    private void Fold(object? sender, RoutedEventArgs e)
    {
        Session.ToggleAll();
        Refresh();
    }

    private void Locate(object? sender, RoutedEventArgs e)
    {
        path.Clear();
        Session.Select(Session.Problem, []);
        Refresh(true);
        ReopenDraft();
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        var modifier = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (!Embedded && modifier && e.Key == Key.S)
        {
            SaveClick(sender, e);
            e.Handled = true;
            return;
        }
        if (e.Source is Visual visual && visual.GetSelfAndVisualAncestors().Any(v => v is TextBox or ComboBox))
        {
            return;
        }
        if (modifier && e.Key is Key.Z or Key.Y)
        {
            History(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        else if (e.Key == Key.Escape)
        {
            canvas.Cancel();
            if (path.Count > 0)
            {
                Back(path.Count - 1);
            }
        }
        else if (canvas.IsFocused && e.Key == Key.F2 && Work.SelectedId is { } selected)
        {
            canvas.OpenField(selected);
        }
        else if (canvas.IsFocused && e.Key is Key.Delete or Key.Back)
        {
            Delete();
        }
        else if (canvas.IsFocused && e.Key is Key.Up or Key.Down)
        {
            var delta = e.Key == Key.Up ? -1 : 1;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                Move(delta);
            }
            else
            {
                var order = Work.Nodes.Walk().ToList();
                var index = order.FindIndex(n => n.Id == Work.SelectedId) + delta;
                if (index >= 0 && index < order.Count)
                {
                    Select(order[index].Id);
                    canvas.Reveal(Work.SelectedId);
                }
            }
        }
        else
        {
            return;
        }
        e.Handled = true;
    }
}
