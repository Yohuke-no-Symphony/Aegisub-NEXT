using System.ComponentModel;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Controls;

/// <summary>Consecutive color previews, input of HEX / RGBA, mode switching, and color selection dialog boxes; only commit the color semantics.</summary>
public sealed partial class ColorDraftInput : UserControl
{
    public static readonly StyledProperty<ColorDraft?> DraftProperty = AvaloniaProperty.Register<ColorDraftInput, ColorDraft?>(nameof(Draft));
    internal static readonly AttachedProperty<Func<SceneColor, bool, CancellationToken, Task<SceneColor?>>?> OpenPickerProperty =
        AvaloniaProperty.RegisterAttached<ColorDraftInput, Visual, Func<SceneColor, bool, CancellationToken, Task<SceneColor?>>?>(
            "OpenPicker", inherits: true);
    private readonly ColorPreviewer preview;
    private readonly StackPanel draftRoot;
    private ColorDraft? model;
    private int focusRevision;

    /// <summary>The compilation binding is only isolated within the internal editing area. The external Draft continues to inherit from the associated panel model.</summary>
    public ColorDraftInput()
    {
        AvaloniaXamlLoader.Load(this);
        draftRoot = this.FindControl<StackPanel>("DraftRoot")!;
        var pickerButton = this.FindControl<Button>("PickerButton")!;
        PickerCommand = new(OpenPickerAsync);
        pickerButton.Command = PickerCommand;
        preview = this.FindControl<ColorPreviewer>("ColorPreview")!;
        this.FindControl<Button>("ModeButton")!.Click += (_, _) =>
        {
            focusRevision++;
            _ = model?.TryToggleInputMode();
        };
        AddHandler(KeyDownEvent, InputKeyDown, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, (sender, args) =>
        {
            if (CommitOnLostFocus && args.Source is TextBox { Name: "ColorInput" } && model is { IsDirty: true } current)
            {
                var revision = ++focusRevision;
                Dispatcher.UIThread.Post(() =>
                {
                    if (revision == focusRevision && !pickerButton.IsFocused && !PickerCommand.IsRunning &&
                        ReferenceEquals(current, model) && this.IsAttachedToVisualTree())
                    {
                        _ = current.TryCommit();
                    }
                }, DispatcherPriority.Background);
            }
        }, RoutingStrategies.Bubble);
        RefreshLanguage();
    }

    public ColorDraft? Draft
    {
        get => GetValue(DraftProperty);
        set => SetValue(DraftProperty, value);
    }

    /// <summary>When the host completes the command input, you can close the local Esc key to resume the process.</summary>
    public bool RestoreOnEscape { get; set; } = true;

    /// <summary>When managing tasks centrally through the host, you can disable the automatic focus loss confirmation mechanism for color input.</summary>
    public bool CommitOnLostFocus { get; set; } = true;

    internal AsyncRelayCommand PickerCommand { get; }

    private async Task OpenPickerAsync(CancellationToken token)
    {
        if (model is not { } current)
        {
            return;
        }

        focusRevision++;
        var revision = current.Revision;
        var initial = current.Value;
        var alphaEnabled = current.IsAlphaEnabled;
        try
        {
            SceneColor? selected;
            if (GetValue(OpenPickerProperty) is { } open)
            {
                selected = await open(initial, alphaEnabled, token);
            }
            else if (TopLevel.GetTopLevel(this) is Window owner)
            {
                selected = (await ShowMessageBox.InputColor(new()
                {
                    Owner = owner,
                    Value = initial,
                    IsAlphaEnabled = alphaEnabled,
                    TitleProvider = () => Localization.Get("ColorPicker.Title"),
                    CancellationToken = token
                })).Value;
            }
            else
            {
                return;
            }

            if (selected is { } color && !token.IsCancellationRequested && ReferenceEquals(current, model) &&
                current.Revision == revision && current.Value == initial && current.IsAlphaEnabled == alphaEnabled &&
                this.IsAttachedToVisualTree())
            {
                current.SetValue(color);
                _ = current.TryCommit();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    /// <summary>Locate the local input based on the fields reported by the page. This does not trigger any validation or focus cycle.</summary>
    public bool TryFocusInvalidField(string? field = null)
    {
        field ??= model?.InvalidFieldKey;
        if (field is null)
        {
            return false;
        }

        var control = this.FindControl<TextBox>("ColorInput")!;
        control.BringIntoView();
        return control.Focus();
    }

    /// <summary>Refresh the shared input text, preserving the original draft and mode.</summary>
    public void RefreshLanguage()
    {
        model?.RefreshLanguage();
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Localization.LanguageChanged += OnLanguageChanged;
        RefreshLanguage();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        PickerCommand.Cancel();
        Localization.LanguageChanged -= OnLanguageChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => RefreshLanguage();

    /// <summary>When replacing the model, rejoin the pure draft subscription; backfilling does not generate user color commits.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DraftProperty)
        {
            if (model is not null)
            {
                PickerCommand.Cancel();
                model.PropertyChanged -= ModelChanged;
            }
            model = Draft;
            focusRevision++;
            if (draftRoot is not null)
            {
                draftRoot.DataContext = model;
            }
            if (model is not null)
            {
                model.PropertyChanged += ModelChanged;
            }
            RefreshPreview();
        }
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ColorDraft.Value) or nameof(ColorDraft.IsAlphaEnabled))
        {
            RefreshPreview();
        }
    }

    private void RefreshPreview()
    {
        if (model is not null && preview is not null)
        {
            preview.HsvColor = SceneColorConversion.ToColor(model.Value).ToHsv();
        }
    }

    private void InputKeyDown(object? sender, KeyEventArgs args)
    {
        if (model is null || args.Source is not Control source)
        {
            return;
        }
        var input = source.GetSelfAndVisualAncestors().OfType<TextBox>().FirstOrDefault(control => control.Name == "ColorInput");
        if (input?.Name is not { } name)
        {
            return;
        }
        if (args.Key == Key.Escape && RestoreOnEscape)
        {
            focusRevision++;
            model.Restore(name);
            args.Handled = true;
        }
        else if (args.Key == Key.Enter)
        {
            _ = model.TryCommit();
            args.Handled = true;
        }
    }
}
