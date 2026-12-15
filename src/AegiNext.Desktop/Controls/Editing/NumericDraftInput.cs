using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls;

/// <summary>Use these universal input controls to handle values that have not been parsed yet. Verification and related tasks are handled by the function panel.</summary>
public sealed class NumericDraftInput : NumericUpDown
{
    public static readonly StyledProperty<string> RawTextProperty =
        AvaloniaProperty.Register<NumericDraftInput, string>(nameof(RawText), string.Empty, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<bool> PreserveDoublePrecisionProperty =
        AvaloniaProperty.Register<NumericDraftInput, bool>(nameof(PreserveDoublePrecision));
    private bool synchronizing;
    private bool preservingDraft;
    private bool initializingDraft;

    /// <summary>Determine whether the title is being updated in the draft, so that consumers can suppress immediate transactions.</summary>
    public bool IsTitleDragging { get; private set; }

    /// <summary>During the initialization and formatting process of the basic value controls, it is important to maintain the original text as the authoritative input.</summary>
    public NumericDraftInput()
    {
        SetCurrentValue(ShowButtonSpinnerProperty, false);
        Initialized += (_, _) =>
        {
            try
            {
                if (initializingDraft)
                {
                    SetCurrentValue(TextProperty, RawText);
                }
            }
            finally
            {
                initializingDraft = false;
            }
        };
    }

    /// <summary>Obtain or set the original draft that contains invalid and incomplete inputs.</summary>
    public string RawText
    {
        get => GetValue(RawTextProperty);
        set => SetValue(RawTextProperty, value);
    }

    /// <summary>Allow effective finite double-precision values to be edited and committed outside the decimal control interface.</summary>
    public bool PreserveDoublePrecision
    {
        get => GetValue(PreserveDoublePrecisionProperty);
        set => SetValue(PreserveDoublePrecisionProperty, value);
    }

    /// <summary>Move the focus to the original input field within the template, for use in field validation purposes.</summary>
    public bool FocusInput()
    {
        this.BringIntoView();
        ApplyTemplate();
        return this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus() ?? Focus();
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(NumericUpDown);

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        initializingDraft = IsSet(RawTextProperty);
        base.OnInitialized();
    }

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        var text = RawText;
        var wasPreservingDraft = preservingDraft;
        preservingDraft = true;
        try
        {
            base.OnApplyTemplate(e);
            SetCurrentValue(TextProperty, text);
        }
        finally
        {
            preservingDraft = wasPreservingDraft;
        }
        ResetHorizontalScrollPosition();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowButtonSpinnerProperty && ShowButtonSpinner)
        {
            SetCurrentValue(ShowButtonSpinnerProperty, false);
        }
        if (change.Property == PreserveDoublePrecisionProperty)
        {
            var text = RawText;
            var wasPreservingDraft = preservingDraft;
            preservingDraft = true;
            try
            {
                SetCurrentValue(TextConverterProperty, PreserveDoublePrecision ? new FiniteDoubleDraftConverter(this) : null);
                SetCurrentValue(TextProperty, text);
            }
            finally
            {
                preservingDraft = wasPreservingDraft;
            }
        }
        if (change.Property == RawTextProperty && !synchronizing && !preservingDraft)
        {
            synchronizing = true;
            try
            {
                SetCurrentValue(TextProperty, RawText);
            }
            finally
            {
                synchronizing = false;
            }
            ResetHorizontalScrollPosition();
        }
    }

    /// <inheritdoc />
    protected override void OnTextChanged(string? oldValue, string? newValue)
    {
        if (!synchronizing && !preservingDraft && !initializingDraft)
        {
            synchronizing = true;
            try
            {
                SetCurrentValue(RawTextProperty, newValue ?? string.Empty);
            }
            finally
            {
                synchronizing = false;
            }
        }
        base.OnTextChanged(oldValue, newValue);
    }

    /// <inheritdoc />
    protected override void OnValueChanged(decimal? oldValue, decimal? newValue)
    {
        var text = RawText;
        if (text.Length == 0)
        {
            base.OnValueChanged(oldValue, newValue);
            return;
        }

        var wasPreservingDraft = preservingDraft;
        preservingDraft = true;
        try
        {
            base.OnValueChanged(oldValue, newValue);
            SetCurrentValue(TextProperty, text);
        }
        finally
        {
            preservingDraft = wasPreservingDraft;
        }
    }

    /// <inheritdoc />
    protected override void OnSpin(SpinEventArgs e)
    {
        e.Handled = true;
    }

    internal void BeginTitleDrag() => IsTitleDragging = true;

    internal void EndTitleDrag() => IsTitleDragging = false;

    /// <inheritdoc />
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        var text = RawText;
        var valid = !PreserveDoublePrecision && decimal.TryParse(text, NumberStyles.Float, NumberFormat ?? CultureInfo.CurrentCulture.NumberFormat,
            out var value) && value >= Minimum && value <= Maximum;
        if (valid)
        {
            base.OnLostFocus(e);
            ResetHorizontalScrollPosition();
            return;
        }
        var wasPreservingDraft = preservingDraft;
        preservingDraft = true;
        try
        {
            base.OnLostFocus(e);
            SetCurrentValue(TextProperty, text);
        }
        finally
        {
            preservingDraft = wasPreservingDraft;
        }
        ResetHorizontalScrollPosition();
    }

    private void ResetHorizontalScrollPosition()
    {
        if (IsKeyboardFocusWithin)
        {
            return;
        }
        var scroll = this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?
            .GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is not null)
        {
            scroll.Offset = new(0, scroll.Offset.Y);
        }
    }
}
