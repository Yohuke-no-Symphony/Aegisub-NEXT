using System.Collections.Immutable;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Rendering;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectDesigner;

public sealed partial class EffectDesignerPreview : UserControl, IDisposable
{
    private readonly EffectDesignerPreviewViewModel model = new();
    private readonly EffectScriptPreviewController preview;
    private readonly VideoFramePresenter presenter;
    private readonly Slider slider;
    private readonly Flyout options;
    private readonly Guid draft = Guid.NewGuid();
    private readonly Lock mailbox = new();
    private EffectScriptPreviewUpdate? pending;
    private DesktopApplicationContext? context;
    private WorkbenchSession? session;
    private TopLevel? host;
    private string? source;
    private long revision;
    private bool updating;
    private bool attached;
    private bool disposed;
    private bool refreshing;
    private bool autoPlay = true;
    private double? requestedFraction;

    public EffectDesignerPreview()
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        presenter = this.FindControl<VideoFramePresenter>("DesignerPreviewFrame")!;
        slider = this.FindControl<Slider>("DesignerPreviewPosition")!;
        options = (Flyout)this.FindControl<Button>("DesignerPreviewOptions")!.Flyout!;
        ((Control)options.Content!).DataContext = model;
        preview = new(QueueUpdate);
        slider.AddHandler(PointerPressedEvent, OnScrubPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(PointerReleasedEvent, OnScrubReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        slider.PointerCaptureLost += OnCaptureLost;
        slider.ValueChanged += OnPositionChanged;
        model.InputChanged += Submit;
    }

    internal Task DisposalCompletion { get; private set; } = Task.CompletedTask;
    internal Task Completion => preview.Completion;
    internal EffectScriptPreviewSnapshot Snapshot => preview.Snapshot;

    internal void Initialize(WorkbenchSession? workbench, DesktopApplicationContext application)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (context is not null)
        {
            throw new InvalidOperationException("The designer preview is already initialized.");
        }
        context = application;
        session = workbench;
        model.HasProject = session is not null;
        if (session is not null)
        {
            session.SelectionChanged += OnSelectionChanged;
            session.Editor.StateChanged += OnSelectionChanged;
            session.SceneEditing.Changed += OnSelectionChanged;
        }
        context.Fonts.Changed += OnFontsChanged;
        context.StylesChanged += OnStylesChanged;
        Localization.LanguageChanged += OnLanguageChanged;
        OnStylesChanged(null, EventArgs.Empty);
        _ = LoadFontsAsync(application);
    }

    internal EffectDesignerPreviewViewModel Inputs => model;

    internal bool Loop
    {
        get => preview.Loop;
        set
        {
            preview.Loop = value;
            this.FindControl<ToolbarToggleButton>("DesignerPreviewLoop")!.IsChecked = value;
        }
    }

    internal void SeekFraction(double fraction)
    {
        if (disposed || !double.IsFinite(fraction))
        {
            return;
        }
        requestedFraction = Math.Clamp(fraction, 0, 1);
        autoPlay = false;
        preview.Pause();
        if (preview.Snapshot.Request is { } request)
        {
            SeekWithin(request, requestedFraction.Value);
        }
    }

    private void SeekWithin(EffectScriptPreviewRequest request, double fraction)
    {
        var duration = request.Input.Options.Duration;
        var frame = request.FrameDuration;
        var frames = (double)duration.Numerator / duration.Denominator * frame.Denominator / frame.Numerator;
        preview.Seek(fraction == 1 ? duration : frame * (long)Math.Floor(fraction * frames));
    }

    internal void ClearSource(bool needsAction = false)
    {
        if (disposed)
        {
            return;
        }
        source = null;
        requestedFraction = null;
        model.ResetParameters();
        Invalidate(string.Empty, needsAction);
    }

    internal void UpdateSource(string value)
    {
        if (disposed || source == value)
        {
            return;
        }
        try
        {
            model.SetSource(value);
            source = value;
            Submit();
        }
        catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException or OverflowException)
        {
            source = null;
            Invalidate(error.Message);
        }
    }

    private async Task LoadFontsAsync(DesktopApplicationContext application)
    {
        try
        {
            await application.Fonts.EnsureLoadedAsync();
        }
        catch (Exception error)
        {
            if (!disposed)
            {
                Invalidate(error.Message);
            }
        }
    }

    private void OnFontsChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Submit);

    private void OnStylesChanged(object? sender, EventArgs e)
    {
        if (context is not null && !disposed)
        {
            model.SetStyles(context.StyleLibrary.Snapshot.Presets);
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        model.RefreshLanguage();
        OnStylesChanged(sender, e);
        Submit();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (disposed || model.IsSample || refreshing)
        {
            return;
        }
        refreshing = true;
        Dispatcher.UIThread.Post(() =>
        {
            refreshing = false;
            if (!model.IsSample)
            {
                Submit();
            }
        });
    }

    private void Submit()
    {
        if (!attached || disposed || context is null || source is null || !IsEffectivelyVisible)
        {
            return;
        }
        try
        {
            if (model.Parameters is not { } parameters || !parameters.TryCapture(out var values))
            {
                Invalidate(Localization.Get("Workbench.EffectParameterInvalid"));
                return;
            }
            EffectScriptPreviewInput input;
            if (model.IsSample)
            {
                if (!model.TryGetSampleDuration(out var duration))
                {
                    Invalidate(Localization.Get("EffectLibrary.EffectPreviewDurationInvalid"));
                    return;
                }
                model.UpdateTiming(source, values);
                input = new(source, new() { Text = model.SampleText, Duration = duration }, model.Style)
                {
                    GenerateKaraoke = model.Karaoke,
                    Parameters = values
                };
            }
            else
            {
                if (session is not { IsClosing: false } active || active.EffectScripts.SelectedTargets() is not { Length: > 0 } targets)
                {
                    model.CanUseVideo = false;
                    Invalidate(Localization.Get("EffectDesigner.PreviewNoSelection"));
                    return;
                }
                var document = active.Editor.Snapshot;
                var path = document.Media?.VideoStreamIndex is not null ? active.Controller.Snapshot.FilePath : null;
                model.CanUseVideo = !string.IsNullOrWhiteSpace(path);
                var start = targets.Min(item => item.Start);
                var end = targets.Max(item => item.End);
                var scale = 640d / Math.Max(document.Width, document.Height);
                input = new(source, new() { Duration = end - start })
                {
                    ProjectTarget = new(document, active.ProjectDirectory, targets.Select(item => item.Id).ToImmutableArray(),
                        active.EffectScripts.TargetContext, start, model.UseVideo ? path : null),
                    OutputWidth = Math.Max(1, (int)Math.Round(document.Width * scale)),
                    OutputHeight = Math.Max(1, (int)Math.Round(document.Height * scale)),
                    Parameters = values
                };
            }
            var scaleFactor = host?.RenderScaling ?? 1;
            var pixelBudget = input.Options.MaximumOutputPixels;
            if (Math.Ceiling(input.OutputWidth * scaleFactor) * Math.Ceiling(input.OutputHeight * scaleFactor) > pixelBudget)
            {
                // Preserve the logical canvas at high DPI while keeping both rounded output edges inside the pixel budget.
                var ratio = Math.Sqrt((double)pixelBudget / input.OutputWidth / input.OutputHeight);
                scaleFactor = Math.Min(Math.Floor(input.OutputWidth * ratio) / input.OutputWidth,
                    Math.Floor(input.OutputHeight * ratio) / input.OutputHeight);
            }
            var request = new EffectScriptPreviewRequest(draft, ++revision, input, scaleFactor, context.Fonts.Catalog);
            if (preview.Submit(request, autoPlay, debounce: revision > 1) && requestedFraction is { } fraction)
            {
                SeekWithin(request, fraction);
            }
        }
        catch (Exception error) when (error is FormatException or ArgumentException or InvalidDataException or
            InvalidOperationException or OverflowException)
        {
            Invalidate(error.Message);
        }
    }

    private void Invalidate(string message, bool needsAction = false)
    {
        preview.Invalidate();
        presenter.Clear();
        model.Show(null, message, needsAction);
    }

    private void QueueUpdate(EffectScriptPreviewUpdate update)
    {
        lock (mailbox)
        {
            if (disposed || !preview.IsCurrent(update))
            {
                return;
            }
            if (pending is null)
            {
                Dispatcher.UIThread.Post(Present);
            }
            pending = update;
        }
    }

    private void Present()
    {
        EffectScriptPreviewUpdate? update;
        lock (mailbox)
        {
            update = pending;
            pending = null;
        }
        if (disposed || !attached || update?.Snapshot.Request is null || !preview.IsCurrent(update))
        {
            return;
        }
        updating = true;
        try
        {
            model.Show(update.Snapshot);
            if (update.ClearFrame || update.Snapshot.Error is not null)
            {
                presenter.Clear();
            }
            if (update.Frame is { } frame)
            {
                presenter.Present(frame);
                preview.AcknowledgePresentation(update);
            }
        }
        finally
        {
            updating = false;
        }
    }

    private void PlayClicked(object? sender, RoutedEventArgs e)
    {
        requestedFraction = null;
        autoPlay = !preview.Snapshot.IsPlaying;
        if (autoPlay)
        {
            preview.Play();
        }
        else
        {
            preview.Pause();
        }
    }

    private void LoopClicked(object? sender, RoutedEventArgs e) =>
        preview.Loop = ((ToolbarToggleButton)sender!).IsChecked == true;

    private void OnScrubPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed)
        {
            preview.BeginScrub();
        }
    }

    private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e) => preview.EndScrub();

    private void OnScrubReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left)
        {
            preview.EndScrub();
        }
    }

    private void OnPositionChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!updating && model.CanPlay && e.NewValue != model.Position)
        {
            requestedFraction = null;
            preview.Seek(MediaTime.FromTimeSpan(TimeSpan.FromSeconds(e.NewValue)));
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!disposed)
        {
            host = TopLevel.GetTopLevel(this);
            if (host is not null)
            {
                host.ScalingChanged += OnScalingChanged;
            }
            attached = true;
            LayoutUpdated += OnLayout;
            OnLayout(null, EventArgs.Empty);
            Submit();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachHost();
        preview.SetVisible(false);
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLayout(object? sender, EventArgs e)
    {
        if (preview.Snapshot.IsVisible != IsEffectivelyVisible)
        {
            preview.SetVisible(IsEffectivelyVisible);
            Submit();
        }
    }

    private void OnScalingChanged(object? sender, EventArgs e) => Submit();

    private void DetachHost()
    {
        options.Hide();
        LayoutUpdated -= OnLayout;
        if (host is not null)
        {
            host.ScalingChanged -= OnScalingChanged;
            host = null;
        }
        attached = false;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        DetachHost();
        model.InputChanged -= Submit;
        Localization.LanguageChanged -= OnLanguageChanged;
        if (session is not null)
        {
            session.SelectionChanged -= OnSelectionChanged;
            session.Editor.StateChanged -= OnSelectionChanged;
            session.SceneEditing.Changed -= OnSelectionChanged;
            session = null;
        }
        if (context is not null)
        {
            context.Fonts.Changed -= OnFontsChanged;
            context.StylesChanged -= OnStylesChanged;
            context = null;
        }
        slider.ValueChanged -= OnPositionChanged;
        slider.RemoveHandler(PointerPressedEvent, OnScrubPressed);
        slider.RemoveHandler(PointerReleasedEvent, OnScrubReleased);
        slider.PointerCaptureLost -= OnCaptureLost;
        presenter.Dispose();
        DisposalCompletion = preview.DisposeAsync().AsTask();
    }
}
