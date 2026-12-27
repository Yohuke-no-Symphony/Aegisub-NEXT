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
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow : Window
{
    private readonly DesktopApplicationContext context;
    private readonly BlockCanvas canvas;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly Stack<(Guid Id, (double Zoom, Vector Pan, bool Fit) View)> path = new();
    private bool updating;
    private bool closed;
    private bool busy;
    private Task<bool>? currentAction;
    private Guid? Root => path.TryPeek(out var step) ? step.Id : null;
    internal EffectDesignerSession Session { get; }
    internal WindowTitleBar TitleBar { get; }
    internal Task DisposalCompletion { get; private set; } = Task.CompletedTask;
    private EffectDesignDocument Work => Session.Document;
    private T Part<T>(string name) where T : Control => this.FindControl<T>(name)!;
    private static string L(string key) => Localization.Get("EffectDesigner." + key);

    public EffectDesignerWindow(DesktopApplicationContext context, WorkbenchSession? session, string? source = null, string? name = null)
    {
        this.context = context;
        Session = new(new(context.LibraryPaths.EffectDesignerDirectory), EffectDesignerSession.NewWork(source, name));
        DataContext = Session;
        AvaloniaXamlLoader.Load(this);
        TitleBar = Part<WindowTitleBar>("DesignerBar");
        canvas = Part<BlockCanvas>("Blocks");
        context.PreferencesChanged += ApplyCanvasPreferences;
        ApplyCanvasPreferences(null, EventArgs.Empty);
        canvas.Pick += Select;
        canvas.EditField += OpenField;
        canvas.Toggle += Toggle;
        canvas.Enter += Enter;
        canvas.DropBlock += (node, slot) => Place(node, slot);
        canvas.AddHere += AddHere;
        canvas.ViewChanged += () => Part<Button>("Scale").Content = canvas.Percent + "%";
        var nameBox = Part<TextBox>("WorkName");
        nameBox.TextChanged += (_, _) =>
        {
            if (!updating && nameBox.Text != Work.Name)
            {
                Session.Edit(Work with { Name = nameBox.Text ?? "" }, "name");
            }
        };
        nameBox.LostFocus += (_, _) => Session.EndInput();
        Part<TextBox>("Search").TextChanged += (_, _) => Palette();
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await Session.FlushAsync();
        };
        Session.Changed += Schedule;
        Session.Validated += Present;
        Localization.LanguageChanged += RefreshLanguage;
        Closed += WindowClosed;
        AddHandler(KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        InitializePreview(session);
        RefreshLanguage(null, EventArgs.Empty);
        Present();
        Opened += (_, _) =>
        {
            LoadLibrary();
            recover = RecoverPublicationsAsync();
        };
    }

    private void ApplyCanvasPreferences(object? sender, EventArgs args) =>
        canvas.ApplyAppearance(context.Preferences.EffectCanvas);

    private void WindowClosed(object? sender, EventArgs e)
    {
        closed = true;
        context.PreferencesChanged -= ApplyCanvasPreferences;
        timer.Stop();
        canvas.Cancel();
        Localization.LanguageChanged -= RefreshLanguage;
        Session.Changed -= Schedule;
        Session.Validated -= Present;
        ClosePreview();
    }

    partial void InitializePreview(WorkbenchSession? session);
    partial void ClosePreview();
    partial void RenderSource(string source);
    partial void AddFormulaControls(EffectDesignNode node, StackPanel inspector);
    partial void AddLibraryControls(StackPanel panel, string query);
    partial void AddVersionControls(EffectDesignNode node, StackPanel inspector);
    partial void LoadLibrary();
    partial void AddActions(StackPanel actions, StackPanel canvasActions);
    partial void AddFileActions(StackPanel actions);
    partial void AddPublishAction(StackPanel actions);

    private void RefreshLanguage(object? sender, EventArgs args)
    {
        var actions = Part<StackPanel>("Actions");
        var canvasActions = Part<StackPanel>("CanvasActions");
        while (actions.Children.Count > 2)
        {
            actions.Children.RemoveAt(2);
        }
        while (canvasActions.Children.Count > 1)
        {
            canvasActions.Children.RemoveAt(1);
        }
        AddActions(actions, canvasActions);
        AddFileActions(actions);
        AddPublishAction(actions);
        Palette();
        Refresh();
    }

    private void Schedule()
    {
        timer.Stop();
        if (Session.Dirty && !closed)
        {
            timer.Start();
        }
        Session.RefreshLabels();
    }

    private void Present()
    {
        PublicationStatus();
        canvas.Show(Work, Root, Session.Problem);
        if (Session.CanRun && Session.ValidSource is { } source)
        {
            RenderSource(source);
        }
        else if (Session.ValidSource == null)
        {
            preview.ClearSource();
        }
    }

    internal async Task<bool> FlushAsync()
    {
        finishInput?.Invoke(true);
        timer.Stop();
        await recover;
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
            var name = Part<TextBox>("WorkName");
            if (name.Text != Work.Name)
            {
                name.Text = Work.Name;
            }
            var crumbs = Part<StackPanel>("Breadcrumbs");
            crumbs.Children.Clear();
            crumbs.Children.Add(ActionButton(L("Canvas"), () => Back(0)));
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
            preview.SeekFraction(fraction);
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
        if (node.VersionId is { } versionId && Work.Nodes.Locate(node.Id) == null &&
            library.FirstOrDefault(v => v.VersionId == versionId) is { } version)
        {
            InsertVersion(version, slot);
            return;
        }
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

    private void MoveUp(object? sender, RoutedEventArgs e) => Move(-1);
    private void MoveDown(object? sender, RoutedEventArgs e) => Move(1);
    private void SaveClick(object? sender, RoutedEventArgs e) => _ = Session.FlushAsync(true);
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
        var all = Work.Nodes.Walk().Where(n => n.IsContainer()).Select(n => n.Id);
        Session.Select(Work.SelectedId, Work.Collapsed.Length == 0 ? [.. all] : []);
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
        if (e.Source is Visual visual && visual.GetSelfAndVisualAncestors().Any(v => v is TextBox or ComboBox))
        {
            return;
        }
        var modifier = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (modifier && e.Key is Key.Z or Key.Y)
        {
            History(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        else if (modifier && e.Key == Key.S)
        {
            _ = Session.FlushAsync(true);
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
