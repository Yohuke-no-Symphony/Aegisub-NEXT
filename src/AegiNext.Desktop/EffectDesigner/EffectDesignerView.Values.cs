using System.Collections.Immutable;
using System.Globalization;
using AegiNext.Core.Effects;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Material.Icons;
using Material.Icons.Avalonia;
using static AegiNext.Desktop.EffectDesigner.BlockFields;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    private static PropertyRowControl ValueRow(string label, Control? editor, Control? action = null) => new()
    {
        Header = label, Content = editor, Actions = action, IsCompact = true, Padding = new(0), SeparatorThickness = new(0)
    };

    private static ToolbarToggleButton FormulaToggle(string key, string label, bool expanded, Action toggle)
    {
        var button = new ToolbarToggleButton
        {
            Name = "FormulaToggle_" + key, IsChecked = expanded,
            Content = new MaterialIcon { Kind = MaterialIconKind.FunctionVariant, Width = 18, Height = 18 }
        };
        var caption = label + " · " + L(expanded ? "CloseExpression" : "EditExpression");
        ToolTip.SetTip(button, caption);
        AutomationProperties.SetName(button, caption);
        button.Click += (_, _) => toggle();
        return button;
    }

    private static string ExpressionLabel(ImmutableArray<EffectScriptFormulaSlot> slots, int index, FormulaKeyframe? frame)
    {
        var role = slots[index].Role;
        var label = role switch
        {
            "progress" => L("SegmentProgress"),
            "value" when frame?.Mode == "factor" => L(frame.Property is "scale" or "mask-scale" ? "ScaleFactor" : "Multiplier"),
            "value" when frame?.Mode == "offset" => L("OffsetValue"),
            "value" when frame != null => FormulaKeyframe.PropertyName(frame.Property),
            _ => FieldLabel(role)
        };
        var count = slots.Count(s => s.Role == role);
        if (count == 1)
        {
            return label;
        }
        var position = slots.Take(index).Count(s => s.Role == role);
        return label + " " + (role == "value" && count <= 3 ? "XYZ"[position].ToString() : (position + 1).ToString(CultureInfo.CurrentCulture));
    }

    private void AddValueInputs(StackPanel panel, InspectorExpression expression, string label, Control toggle,
        IReadOnlyDictionary<string, EffectScriptParameterValue> parameters, List<Control> locked,
        Action<Control?> lockSiblings, Action<Control> restore)
    {
        var slot = expression.Slot;
        var percent = expression.IsPercentage;
        var parts = Components(slot);
        var simple = parts.All(p => percent ? InspectorValue.TryFormatPercent(p.Text, out _) : IsLiteral(p.Text));
        var choices = parameters.Where(p => expression.Accepts(p.Value.Kind)).Select(p => p.Key).ToArray();
        var selected = Array.IndexOf(choices, slot.Text);
        if (!simple && selected < 0)
        {
            var summary = new TextBlock { Text = slot.Text, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(summary, slot.Text);
            panel.Children.Add(ValueRow(label, summary, toggle));
            return;
        }

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        error.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("PreviewError"));
        if (choices.Length > 0)
        {
            var source = new ComboBox
            {
                Name = "ValueSource_" + expression.Key, HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = choices.Select(name => L("Parameter") + " · " + name).Prepend(L("FixedValue")).ToArray(),
                SelectedIndex = selected + 1
            };
            AutomationProperties.SetName(source, label);
            var sourceRow = ValueRow(label, source, toggle);
            locked.Add(source);
            source.SelectionChanged += (_, _) =>
            {
                var next = source.SelectedIndex - 1;
                if (next < -1 || next == selected)
                {
                    return;
                }
                // Detaching a reference uses the declared default, never a temporary preview override.
                var replacement = next < 0 ? parameters[slot.Text].ToSource() : choices[next];
                Session.EndInput();
                if (expression.Apply(replacement) is { } issue)
                {
                    source.SelectedIndex = selected + 1;
                    error.Text = issue;
                    error.IsVisible = true;
                    return;
                }
                Session.EndInput();
                Refresh();
            };
            if (selected >= 0)
            {
                source.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                source.SelectionBoxItemTemplate = new FuncDataTemplate<string>((caption, _) =>
                    ParameterCaption(caption ?? slot.Text, slot.Text));
                ToolTip.SetTip(source, source.SelectedItem);
                panel.Children.Add(ParameterGroup(expression.Key, sourceRow, slot.Text, parameters[slot.Text], percent));
                panel.Children.Add(error);
                return;
            }
            panel.Children.Add(sourceRow);
        }

        var inputs = new Grid { ColumnSpacing = 5, RowSpacing = 4 };
        var columns = Math.Min(parts.Length, 2);
        for (var column = 0; column < columns; column++)
        {
            inputs.ColumnDefinitions.Add(new(GridLength.Star));
        }
        for (var i = 0; i < parts.Length; i++)
        {
            if (i % columns == 0)
            {
                inputs.RowDefinitions.Add(new(GridLength.Auto));
            }
            var component = parts.Length == 1 ? -1 : i;
            var axis = component < 0 ? "" : (parts.Length == 4 ? "RGBA" : "XYZ")[i].ToString();
            var caption = percent && parts.Length == 2 ? L(i == 0 ? "Horizontal" : "Vertical") : axis;
            var raw = parts[i].Text;
            var display = percent && InspectorValue.TryFormatPercent(raw, out var number) ? number : raw;
            var pending = expression.Draft(component);
            var input = new TextBox
            {
                Name = "DirectValue_" + expression.Key + (axis.Length == 0 ? "" : "_" + axis),
                Text = pending ?? display,
                InnerLeftContent = axis.Length == 0 ? null : ValueUnit(caption),
                InnerRightContent = percent ? ValueUnit("%") : null,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(input, (label + " " + caption).TrimEnd() + (percent ? " %" : ""));
            Grid.SetColumn(input, i % columns);
            Grid.SetRow(input, i / columns);
            inputs.Children.Add(input);
            locked.Add(input);
            if (pending != null)
            {
                restore(input);
                error.Text = Localization.Get("Workbench.InvalidValue");
                error.IsVisible = true;
            }

            input.LostFocus += (_, _) => Session.EndInput();
            input.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Escape && error.IsVisible)
                {
                    input.Text = display;
                    args.Handled = true;
                }
                else if (args.Key == Key.Enter && !error.IsVisible)
                {
                    canvas.Focus();
                    args.Handled = true;
                }
            };
            input.PropertyChanged += (_, change) =>
            {
                if (change.Property != TextBox.TextProperty || updating)
                {
                    return;
                }
                var text = input.Text ?? "";
                if (text == display)
                {
                    // Cancelling a draft must not normalize a literal such as 0.750 to 0.75.
                    error.IsVisible = false;
                    lockSiblings(null);
                    expression.SaveDraft(null);
                    return;
                }
                var value = text.Trim();
                var valid = percent ? InspectorValue.TryParsePercent(value, out value) : IsLiteral(value);
                var issue = valid ? expression.Apply(value, component) : Localization.Get("Workbench.InvalidValue");
                error.Text = issue;
                error.IsVisible = issue != null;
                if (issue == null)
                {
                    display = text;
                }
                else
                {
                    lockSiblings(input);
                    expression.SaveDraft(text, component);
                }
            };
        }
        panel.Children.Add(choices.Length == 0 ? ValueRow(label, inputs, toggle) : inputs);
        panel.Children.Add(error);
    }

    private static TextBlock ValueUnit(string text) => new()
    {
        Text = text, Classes = { "field" }, VerticalAlignment = VerticalAlignment.Center, Margin = new(5, 0)
    };

    private static bool IsLiteral(string text)
    {
        try
        {
            return EffectScriptFormula.Parse(text) is { Kind: EffectScriptExpressionKind.LITERAL } or
                { Kind: EffectScriptExpressionKind.UNARY, Text: "+" or "-", Arguments: [{ Kind: EffectScriptExpressionKind.LITERAL }] };
        }
        catch (EffectScriptException)
        {
            return false;
        }
    }

    private static TextBlock ParameterCaption(string caption, string name)
    {
        var label = new TextBlock { Text = caption, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SizeChanged += (_, args) =>
        {
            using var full = WorkbenchTextFormatting.CreateLayout(label, caption, label.FontSize, label.Foreground);
            label.Text = full.Width <= args.NewSize.Width ? caption : name;
        };
        return label;
    }

    private Border ParameterGroup(string key, PropertyRowControl source, string name, EffectScriptParameterValue declared, bool percent)
    {
        source.Padding = new Thickness(0, 0, 0, 6);
        source.SeparatorThickness = new Thickness(0, 0, 0, 1);
        var defaults = ValueRow(FieldLabel("default"), ParameterReadout(declared, percent));
        defaults.Name = "ParameterDefault";
        var previewValue = ValueRow(L("PreviewValue"), null);
        previewValue.Name = "ParameterPreview";
        previewValuesChanged += Update;
        Update();
        return new Border
        {
            Name = "ParameterGroup_" + key, Classes = { "parameter-group" },
            Child = new StackPanel { Spacing = 6, Children = { source, defaults, previewValue } }
        };

        void Update()
        {
            var value = preview?.Inputs.ParameterValues?.GetValueOrDefault(name);
            previewValue.Content = value != null && value.Kind == declared.Kind && value != declared
                ? ParameterReadout(value, percent) : null;
            previewValue.IsVisible = previewValue.Content != null;
        }
    }

    private static Control ParameterReadout(EffectScriptParameterValue value, bool percent)
    {
        var source = value.ToSource();
        var parts = Components(new("value", 0, source));
        if (parts.Length == 1)
        {
            return Readout(source);
        }

        var axes = parts.Length == 4 ? "RGBA" : "XYZ";
        var columns = parts.Length == 4 ? 2 : parts.Length;
        var values = new UniformGrid { Columns = columns };
        for (var i = 0; i < parts.Length; i++)
        {
            var label = percent && parts.Length == 2 ? L(i == 0 ? "Horizontal" : "Vertical") : axes[i].ToString();
            var axis = new TextBlock { Text = label, Classes = { "field" }, VerticalAlignment = VerticalAlignment.Center };
            var number = Readout(parts[i].Text);
            number.Name = "Value_" + axes[i];
            Grid.SetColumn(number, 1);
            var cell = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 6, Children = { axis, number } };
            values.Children.Add(i % columns == 0 ? cell : new Border { Classes = { "parameter-axis" }, Child = cell });
        }
        return values;

        TextBlock Readout(string text) => new()
        {
            Text = percent && InspectorValue.TryFormatPercent(text, out var display) ? display + "%" : text,
            FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        };
    }
}
