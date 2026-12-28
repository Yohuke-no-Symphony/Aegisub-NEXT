using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.LogicalTree;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>Common attributes for the title, values, and optional operation area of the compose. It is used solely to manage the visual and responsive layout of the workbench.</summary>
[TemplatePart("PART_RowGrid", typeof(Grid))]
[TemplatePart("PART_ActionsPresenter", typeof(ContentPresenter))]
public sealed class PropertyRowControl : HeaderedContentControl
{
    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<PropertyRowControl, object?>(nameof(Actions));
    public static readonly StyledProperty<IDataTemplate?> ActionsTemplateProperty =
        AvaloniaProperty.Register<PropertyRowControl, IDataTemplate?>(nameof(ActionsTemplate));
    public static readonly StyledProperty<bool> IsVectorProperty =
        AvaloniaProperty.Register<PropertyRowControl, bool>(nameof(IsVector));
    public static readonly StyledProperty<bool> IsHeaderFlexibleProperty =
        AvaloniaProperty.Register<PropertyRowControl, bool>(nameof(IsHeaderFlexible));
    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<PropertyRowControl, bool>(nameof(IsCompact));
    public static readonly StyledProperty<bool> IsStackedProperty =
        AvaloniaProperty.Register<PropertyRowControl, bool>(nameof(IsStacked));
    public static readonly StyledProperty<Thickness> SeparatorThicknessProperty =
        AvaloniaProperty.Register<PropertyRowControl, Thickness>(nameof(SeparatorThickness), new(0, 0, 0, 1));

    private Grid? grid;
    private ContentPresenter? valuePresenter;
    private ContentPresenter? actionsPresenter;
    private bool? currentStackedLayout;

    /// <summary>Gets or sets the optional operation content; the control's content remains within the data context and name range defined by the host.</summary>
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    /// <summary>retrieves or sets the data template for the operation content.</summary>
    public IDataTemplate? ActionsTemplate
    {
        get => GetValue(ActionsTemplateProperty);
        set => SetValue(ActionsTemplateProperty, value);
    }

    /// <summary>Determines or sets whether the value is a vector. If the value is a vector, it will be arranged in a horizontal or vertical layout depending on the threshold value.</summary>
    public bool IsVector
    {
        get => GetValue(IsVectorProperty);
        set => SetValue(IsVectorProperty, value);
    }

    /// <summary>Lets the header fill the available space and sizes the editor to its desired width.</summary>
    public bool IsHeaderFlexible
    {
        get => GetValue(IsHeaderFlexibleProperty);
        set => SetValue(IsHeaderFlexibleProperty, value);
    }

    /// <summary>Uses a shorter title column for compact inspectors.</summary>
    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>Determines whether values should be forced to be placed below the title. Otherwise, the layout will be determined automatically based on the line width.</summary>
    public bool IsStacked
    {
        get => GetValue(IsStackedProperty);
        set => SetValue(IsStackedProperty, value);
    }

    /// <summary>Gets or sets the width of the separator line between attribute rows.</summary>
    public Thickness SeparatorThickness
    {
        get => GetValue(SeparatorThicknessProperty);
        set => SetValue(SeparatorThicknessProperty, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(PropertyRowControl);

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        grid = e.NameScope.Find<Grid>("PART_RowGrid");
        valuePresenter = e.NameScope.Find<ContentPresenter>("PART_ContentPresenter");
        actionsPresenter = e.NameScope.Find<ContentPresenter>("PART_ActionsPresenter");
        currentStackedLayout = null;
        RefreshLayout();
    }

    /// <inheritdoc />
    protected override bool RegisterContentPresenter(ContentPresenter presenter)
    {
        return presenter.Name == "PART_ActionsPresenter" || base.RegisterContentPresenter(presenter);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActionsProperty)
        {
            if (change.OldValue is ILogical oldChild)
            {
                LogicalChildren.Remove(oldChild);
            }
            if (change.NewValue is ILogical newChild)
            {
                LogicalChildren.Add(newChild);
            }
        }
        if (change.Property == IsHeaderFlexibleProperty || change.Property == IsCompactProperty ||
            IsCompact && change.Property == ActionsProperty)
        {
            currentStackedLayout = null;
            RefreshLayout();
        }
        else if (change.Property == BoundsProperty || change.Property == IsVectorProperty || change.Property == IsStackedProperty)
        {
            RefreshLayout();
        }
    }

    private void RefreshLayout()
    {
        if (grid is null || valuePresenter is null || actionsPresenter is null)
        {
            return;
        }
        var stacked = IsStacked || !IsHeaderFlexible && Bounds.Width < (IsCompact ? 210 : 350) || IsVector && Bounds.Width < 520;
        if (currentStackedLayout == stacked)
        {
            return;
        }
        currentStackedLayout = stacked;
        grid.ColumnDefinitions = new(stacked ? "*,Auto" : IsHeaderFlexible ? "*,Auto,Auto" : IsCompact ? "56,*,Auto" : "108,*,Auto");
        Grid.SetColumn(valuePresenter, stacked ? 0 : 1);
        Grid.SetRow(valuePresenter, stacked ? 1 : 0);
        Grid.SetColumnSpan(valuePresenter, stacked || IsCompact && Actions == null ? 2 : 1);
        Grid.SetColumn(actionsPresenter, stacked ? 1 : 2);
    }
}
