using System.Diagnostics;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls;

internal sealed class SubtitleStylePresetPreview : Decorator
{
    public static readonly StyledProperty<SubtitleStyle?> PreviewStyleProperty =
        AvaloniaProperty.Register<SubtitleStylePresetPreview, SubtitleStyle?>(nameof(PreviewStyle));
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<SubtitleStylePresetPreview, string?>(nameof(Text));

    private readonly VideoFramePresenter presenter = new() { IsHitTestVisible = false };
    private CancellationTokenSource? request;
    private bool inViewport;

    public SubtitleStylePresetPreview()
    {
        Child = presenter;
    }

    public SubtitleStyle? PreviewStyle
    {
        get => GetValue(PreviewStyleProperty);
        set => SetValue(PreviewStyleProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        EffectiveViewportChanged += OnViewportChanged;
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        EffectiveViewportChanged -= OnViewportChanged;
        inViewport = false;
        CancelPreview();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PreviewStyleProperty || change.Property == TextProperty ||
            change.Property == SubtitleStylePresetPicker.FontCatalogProperty)
        {
            CancelPreview();
            RequestPreview();
        }
    }

    private void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        var visible = e.EffectiveViewport.Intersects(new Rect(Bounds.Size));
        if (inViewport == visible)
        {
            return;
        }

        inViewport = visible;
        if (inViewport)
        {
            RequestPreview();
        }
        else
        {
            CancelPreview();
        }
    }

    private void RequestPreview()
    {
        if (!inViewport || PreviewStyle is not { } style || string.IsNullOrWhiteSpace(Text))
        {
            return;
        }

        request = new();
        _ = LoadPreviewAsync(style, Text, request.Token);
    }

    private async Task LoadPreviewAsync(SubtitleStyle style, string text, CancellationToken token)
    {
        var fonts = GetValue(SubtitleStylePresetPicker.FontCatalogProperty);
        try
        {
            var frame = await Task.Run(() => SubtitleStylePreviewRenderer.RenderThumbnail(style, text, fonts, token), token)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    presenter.Present(frame);
                }
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Trace.TraceError("Subtitle style preset preview failed: {0}", error);
        }
    }

    private void CancelPreview()
    {
        if (request is not null)
        {
            request.Cancel();
            request.Dispose();
            request = null;
            presenter.Clear();
        }
    }
}
