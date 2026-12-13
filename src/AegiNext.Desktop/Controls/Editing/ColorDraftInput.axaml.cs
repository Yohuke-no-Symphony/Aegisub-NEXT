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

/// <summary>连贯的颜色预览、HEX / RGBA 输入、模式切换与取色对话框；只提交颜色语义。</summary>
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

    /// <summary>仅隔离内部编辑区的编译绑定上下文，外部 Draft 继续继承所属面板模型。</summary>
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

    /// <summary>宿主接管输入完成命令时，可关闭本地 Esc 恢复。</summary>
    public bool RestoreOnEscape { get; set; } = true;

    /// <summary>由宿主统一管理事务时，可关闭颜色原始输入的自动失焦确认。</summary>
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

    /// <summary>按页面报告的字段定位本地输入，不触发验证或焦点回环。</summary>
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

    /// <summary>刷新共享输入文案，保留原始草稿和模式。</summary>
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

    /// <summary>模型替换时重接纯草稿订阅；回填不产生用户颜色提交。</summary>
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
