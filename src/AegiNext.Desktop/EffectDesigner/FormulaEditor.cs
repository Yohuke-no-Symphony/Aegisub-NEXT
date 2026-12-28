using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.VisualTree;
using Material.Icons;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.EffectDesigner;

/// <summary>Edits one expression without introducing a second script or a separate undo stack.</summary>
internal sealed class FormulaEditor : UserControl
{
    private static readonly string[] binary = ["+", "-", "*", "/", "%", "==", "!=", "<", "<=", ">", ">=", "and", "or"];
    private static readonly string[] unary = ["+", "-", "not"];
    private readonly SegmentedRadioButton blocks = new() { Name = "FormulaBlocks" };
    private readonly SegmentedRadioButton formula = new() { Name = "FormulaTextMode" };
    private readonly TextBox input = new() { Name = "FormulaInput", TextWrapping = TextWrapping.Wrap, MaxHeight = 120 };
    private readonly TextBlock error = new() { Name = "FormulaError", TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel rows = new() { Spacing = 3 };
    private readonly ScrollViewer tree;
    private readonly FormulaEditorState model;
    private readonly Cursor gripCursor = new(StandardCursorType.SizeAll);
    private readonly string[] variables;
    private readonly Dictionary<Border, ImmutableArray<int>> paths = [];
    private bool syncing;
    private IPointer? drag;
    private ImmutableArray<int> origin;
    private Border? highlight;

    public FormulaEditor(string expression, Action<string> commit, Func<string, string?>? validate = null,
        Action<string?>? draftChanged = null, string? initialDraft = null, IEnumerable<string>? variables = null)
    {
        model = new(expression, commit, validate, draftChanged, initialDraft);
        this.variables = variables?.Distinct(StringComparer.Ordinal).ToArray() ?? [];
        var group = Guid.NewGuid().ToString("N");
        blocks.GroupName = group;
        formula.GroupName = group;
        blocks.Padding = formula.Padding = new Thickness(8, 2);
        blocks.Bind(ContentControl.ContentProperty, Localization.Observe("EffectDesigner.BuildExpression"));
        formula.Bind(ContentControl.ContentProperty, Localization.Observe("EffectDesigner.WriteExpression"));
        input.Bind(AutomationProperties.NameProperty, Localization.Observe("EffectDesigner.Formula"));
        error.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("PreviewError"));
        tree = new()
        {
            Name = "FormulaTree", Content = rows, MaxHeight = 320,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Children = { blocks, formula } },
                input, tree, error
            }
        };
        blocks.Click += (_, _) => SetMode(true);
        formula.Click += (_, _) => SetMode(false);
        input.PropertyChanged += (_, change) =>
        {
            if (!syncing && change.Property == TextBox.TextProperty)
            {
                model.Edit(input.Text ?? "");
                RefreshError();
            }
        };
        AddHandler(KeyDownEvent, HandleKey, RoutingStrategies.Tunnel);
        PointerMoved += MoveDrag;
        PointerReleased += EndDrag;
        PointerCaptureLost += (_, _) => CancelDrag();
        DetachedFromVisualTree += (_, _) => CancelDrag();
        SetMode(initialDraft == null && model.CanShowBlocks);
    }

    private void HandleKey(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape)
        {
            return;
        }
        if (drag != null)
        {
            CancelDrag();
        }
        else if (model.Error != null)
        {
            model.Restore();
            SetMode(tree.IsVisible && model.CanShowBlocks);
        }
        else
        {
            return;
        }
        args.Handled = true;
    }

    private void SetMode(bool showBlocks)
    {
        CancelDrag();
        syncing = true;
        try
        {
            blocks.IsChecked = showBlocks;
            formula.IsChecked = !showBlocks;
            input.Text = model.Text;
            input.IsVisible = !showBlocks;
            tree.IsVisible = showBlocks;
            if (showBlocks)
            {
                Rebuild();
            }
            RefreshError();
        }
        finally
        {
            syncing = false;
        }
    }

    private void RefreshError(TextBox? invalidLeaf = null)
    {
        error.Text = model.Error;
        error.IsVisible = model.Error != null;
        blocks.IsEnabled = model.CanShowBlocks;
        foreach (var row in paths.Keys)
        {
            row.IsEnabled = model.CanShowBlocks || invalidLeaf == null || row.Child is Grid grid && grid.Children.Contains(invalidLeaf);
        }
    }

    private void Rebuild()
    {
        var wasSyncing = syncing;
        syncing = true;
        try
        {
            CancelDrag();
            paths.Clear();
            rows.Children.Clear();
            if (model.Root is { } root)
            {
                Append(root, []);
            }
            RefreshError();
        }
        finally
        {
            syncing = wasSyncing;
        }
    }

    private void Append(EffectScriptExpression expression, ImmutableArray<int> path)
    {
        var frame = new Border
        {
            Name = "FormulaRow_" + string.Join('_', path),
            Margin = new(path.Length * 12, 0, 0, 0),
            BorderThickness = new(1), CornerRadius = new(5), Padding = new(2),
            MinWidth = 148
        };
        frame.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("PreviewBorder"));
        frame.Bind(Border.BackgroundProperty, new DynamicResourceExtension("PreviewSurface"));
        paths.Add(frame, path);
        var grid = new Grid { ColumnDefinitions = new("18,*,26"), ColumnSpacing = 3 };
        frame.Child = grid;
        var grip = new Border
        {
            Background = Brushes.Transparent, Cursor = gripCursor,
            Child = new MaterialIcon { Kind = MaterialIconKind.DragVertical, Width = 16, Height = 16 }
        };
        grip.Bind(ToolTip.TipProperty, Localization.Observe("EffectDesigner.FormulaDrag"));
        grip.PointerPressed += (_, args) => BeginDrag(args, path);
        grid.Children.Add(grip);
        var value = CreateValue(expression, path);
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        var more = new Button
        {
            Name = "FormulaEdit_" + string.Join('_', path), Padding = new(2),
            HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new MaterialIcon { Kind = MaterialIconKind.DotsHorizontal, Width = 16, Height = 16 }
        };
        more.Bind(ToolTip.TipProperty, Localization.Observe("EffectDesigner.FormulaMenu"));
        more.Bind(AutomationProperties.NameProperty, Localization.Observe("EffectDesigner.FormulaMenu"));
        more.Click += (_, _) => OpenMenu(more, path);
        Grid.SetColumn(more, 2);
        grid.Children.Add(more);
        rows.Children.Add(frame);
        for (var index = 0; index < expression.Arguments.Length; index++)
        {
            Append(expression.Arguments[index], path.Add(index));
        }
    }

    private Control CreateValue(EffectScriptExpression expression, ImmutableArray<int> path)
    {
        var suffix = string.Join('_', path);
        if (expression.Kind == EffectScriptExpressionKind.CALL)
        {
            return new TextBlock { Text = expression.Text, VerticalAlignment = VerticalAlignment.Center };
        }
        if (expression.Kind is EffectScriptExpressionKind.UNARY or EffectScriptExpressionKind.BINARY)
        {
            var choice = new ComboBox
            {
                Name = "FormulaOperator_" + suffix, HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = expression.Kind == EffectScriptExpressionKind.BINARY ? binary : unary,
                SelectedItem = expression.Text
            };
            choice.SelectionChanged += (_, _) =>
            {
                if (!syncing && choice.SelectedItem is string operation)
                {
                    model.ChangeOperator(path, operation);
                    RefreshError();
                }
            };
            return choice;
        }

        if (expression.Literal is { Kind: EffectScriptParameterKind.BOOLEAN } literal)
        {
            var check = new CheckBox { Name = "FormulaSwitch_" + suffix, IsChecked = literal.Boolean };
            check.Bind(AutomationProperties.NameProperty, Localization.Observe("EffectDesigner.Choice.boolean"));
            check.Click += (_, _) =>
            {
                model.Replace(path, check.IsChecked == true ? "true" : "false");
                RefreshError();
            };
            return check;
        }
        var quoted = expression.Literal?.Kind == EffectScriptParameterKind.STRING;
        var leaf = new TextBox { Name = "FormulaTerm_" + suffix, Text = quoted ? expression.Literal?.Text : expression.Text, MinWidth = 64 };
        leaf.Bind(AutomationProperties.NameProperty, Localization.Observe("EffectDesigner.Formula"));
        leaf.PropertyChanged += (_, change) =>
        {
            if (!syncing && change.Property == TextBox.TextProperty)
            {
                var value = leaf.Text ?? "";
                model.Replace(path, quoted ? EffectScriptParameterValue.FromString(value).ToSource() : value);
                RefreshError(leaf);
            }
        };
        leaf.LostFocus += (_, _) =>
        {
            if (!syncing && model.CanShowBlocks && tree.IsVisible && leaf.IsAttachedToVisualTree() &&
                model.Get(path).Arguments.Length > 0)
            {
                Rebuild();
            }
        };
        return leaf;
    }

    private void OpenMenu(Button anchor, ImmutableArray<int> path)
    {
        var current = model.Get(path);
        var source = EffectScriptFormula.Format(current);
        var menu = new ContextMenu();
        if (path.Length != 0)
        {
            var keep = new MenuItem { Header = Localization.Get("EffectDesigner.FormulaKeep") };
            keep.Click += (_, _) =>
            {
                model.Replace(path.RemoveAt(path.Length - 1), source);
                Rebuild();
            };
            menu.Items.Add(keep);
        }
        if (variables.Length > 0)
        {
            var names = new MenuItem { Header = Localization.Get("EffectDesigner.FormulaVariables") };
            foreach (var name in variables)
            {
                names.Items.Add(Item(name, name));
            }
            menu.Items.Add(names);
        }
        foreach (var operators in new[] { binary[..5], binary[5..11], binary[11..] })
        {
            var category = new MenuItem { Header = string.Join("   ", operators) };
            foreach (var operation in operators)
            {
                var right = operation switch
                {
                    "and" or "or" => "true",
                    "*" or "/" or "%" => "1",
                    "==" or "!=" or ">" or "<" or ">=" or "<=" => "(" + source + ")",
                    _ => "0"
                };
                category.Items.Add(Item($"(…) {operation} …", $"({source}) {operation} {right}"));
            }
            menu.Items.Add(category);
        }
        foreach (var operation in unary)
        {
            menu.Items.Add(Item(operation + " (…)", $"{operation} ({source})"));
        }
        var constants = new MenuItem { Header = "0   1s   true   \"…\"" };
        foreach (var value in new[] { "0", "1s", "true", "false", "\"\"", "vec2(0, 0)", "vec3(0, 0, 0)", "rgba(1, 1, 1, 1)" })
        {
            constants.Items.Add(Item(value, value));
        }
        menu.Items.Add(constants);
        anchor.ContextMenu = menu;
        menu.Open();

        MenuItem Item(string label, string replacement)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                model.Replace(path, replacement);
                SetMode(model.CanShowBlocks);
            };
            return item;
        }
    }

    private void BeginDrag(PointerPressedEventArgs args, ImmutableArray<int> path)
    {
        if (drag != null || !args.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !model.CanShowBlocks)
        {
            return;
        }
        drag = args.Pointer;
        origin = path;
        drag.Capture(this);
        args.Handled = true;
    }

    private void MoveDrag(object? sender, PointerEventArgs args)
    {
        if (drag != args.Pointer)
        {
            return;
        }
        SetHighlight(Hit(args));
        args.Handled = true;
    }

    private Border? Hit(PointerEventArgs args)
    {
        if (!new Rect(tree.Bounds.Size).Contains(args.GetPosition(tree)))
        {
            return null;
        }
        foreach (var (row, path) in paths)
        {
            if (!path.SequenceEqual(origin) && new Rect(row.Bounds.Size).Contains(args.GetPosition(row)))
            {
                return row;
            }
        }
        return null;
    }

    private void EndDrag(object? sender, PointerReleasedEventArgs args)
    {
        if (drag != args.Pointer)
        {
            return;
        }
        args.Handled = true;
        var target = Hit(args);
        var source = origin;
        CancelDrag();
        if (target != null && paths.TryGetValue(target, out var path))
        {
            model.Replace(path, EffectScriptFormula.Format(model.Get(source)));
            SetMode(model.CanShowBlocks);
        }
    }

    private void SetHighlight(Border? row)
    {
        if (highlight == row)
        {
            return;
        }
        highlight?.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("PreviewBorder"));
        highlight = row;
        highlight?.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("WorkbenchDockActiveForeground"));
    }

    private void CancelDrag()
    {
        SetHighlight(null);
        var captured = drag;
        drag = null;
        captured?.Capture(null);
    }
}
