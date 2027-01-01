using System.Globalization;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using static AegiNext.Desktop.EffectDesigner.BlockFields;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    private Guid? inlineFrame;
    private (Guid Node, int Index) currentFormula;

    private TextBox? directiveInput;
    private Action? previewValuesChanged;

    private void OnPreviewParameterValuesChanged() => previewValuesChanged?.Invoke();

    private string InspectorTitle(EffectDesignNode node)
    {
        var title = BlockPalette.Label(node.Kind);
        if (node.Kind == "at")
        {
            while (Work.Nodes.Locate(node.Id)?.Parent is { } parent)
            {
                node = CurrentNode(parent);
                if (node.Kind == "segment" && Read(node).FirstOrDefault() is { Key: "name" } name)
                {
                    return title + " · " + name.Display(name.Value);
                }
            }
        }
        return title;
    }

    partial void AddFormulaControls(EffectDesignNode node, StackPanel inspector)
    {
        if (node.Kind == "group")
        {
            if (!node.Ports.IsEmpty || node.Children.IsEmpty || node.Children.Any(n => n.Kind != "at"))
            {
                return;
            }
            node = ChooseFrame(node, inspector);
        }

        var slots = EffectDesignScript.GetExpressions(node.Text);
        var draft = Work.Drafts.GetValueOrDefault(node.Id);
        var firstField = inspector.Children.Count;
        var fields = new StackPanel { Spacing = inspector.Spacing };
        var switches = new Dictionary<string, (string Label, CheckBox Check)>();
        var curve = AddDirectiveFields(node, fields, switches);
        if (fields.Children.Count > 0)
        {
            inspector.Children.Add(fields);
        }
        if (slots.IsEmpty || node.Text == "unit karaoke" && !Variables(node).Contains("karaoke"))
        {
            return;
        }
        if (draft?.StartsWith("slot:", StringComparison.Ordinal) == true)
        {
            AddSwitchRows(fields);
            fields.IsEnabled = false;
            inspector.Children.Add(ActionButton(L("Locate"), () => Locate(null, new())));
            return;
        }

        var parameters = InspectorValue.Parameters(Work);
        var frame = FormulaKeyframe.Read(node.Text, slots);
        SetCurveVisibility(frame);
        var locked = new List<Control> { fields };
        locked.AddRange(switches.Values.Select(option => option.Check));
        if (Session.Selected?.Id == node.Id && directiveInput != null)
        {
            locked.Add(directiveInput);
        }
        // A node owns one unfinished expression. Keep its editor available and lock its siblings.
        Control? pending = null;
        StackPanel? components = null;
        for (var index = 0; index < slots.Length; index++)
        {
            var value = new StackPanel { Spacing = 5 };
            AddExpression(value, index);
            if (slots[index].Role == "progress")
            {
                inspector.Children.Insert(firstField, InspectorField(value));
            }
            else if (slots[index].Role == "value" && frame != null)
            {
                // A keyframe can spell out the axes of one value as separate arguments.
                if (components == null)
                {
                    components = new StackPanel { Spacing = 5 };
                    inspector.Children.Add(InspectorField(components));
                }
                components.Children.Add(value);
            }
            else
            {
                inspector.Children.Add(InspectorField(value));
            }
        }
        AddSwitchRows(inspector);
        LockSiblings(pending);

        void AddSwitchRows(StackPanel target)
        {
            foreach (var (label, check) in switches.Values)
            {
                target.Children.Add(InspectorField(ValueRow(label, null, check)));
            }
        }

        void SetCurveVisibility(FormulaKeyframe? key)
        {
            if (curve != null)
            {
                // An implicit curve at the end has no outgoing interval. Keep explicit curves editable.
                curve.IsVisible = key is not { Curve.Length: 0 } ||
                    !decimal.TryParse(key.Progress, NumberStyles.Float, CultureInfo.InvariantCulture, out var progress) || progress != 1;
            }
        }

        void LockSiblings(Control? active)
        {
            foreach (var control in locked)
            {
                control.IsEnabled = active == null || control == active;
            }
        }

        void AddExpression(StackPanel panel, int index)
        {
            var expression = new InspectorExpression(Session, node, slots, index, changed =>
            {
                LockSiblings(null);
                if (slots[index].Role == "progress")
                {
                    SetCurveVisibility(FormulaKeyframe.Read(changed.Text));
                }
                SyncDirective(changed);
            });
            var label = ExpressionLabel(slots, index, frame);
            var formulaDraft = expression.Draft();
            var expanded = formulaDraft != null || draft == null && currentFormula == (node.Id, index);
            var toggle = FormulaToggle(expression.Key, label, expanded, () =>
            {
                Session.EndInput();
                currentFormula = expanded ? default : (node.Id, index);
                Refresh();
            });
            locked.Add(toggle);
            // An enabled step, repeat or cycle belongs to its value, including in formula mode.
            Control actions = switches.Remove(expression.Slot.Role, out var option)
                ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { toggle, option.Check } }
                : toggle;
            if (!expanded)
            {
                AddValueInputs(panel, expression, label, actions, parameters, locked, LockSiblings, input => pending = input);
                return;
            }

            FormulaEditor? editor = null;
            editor = new FormulaEditor(expression.Slot.Text, expression.Commit, expression.Validate, text =>
            {
                LockSiblings(text == null ? null : editor);
                expression.SaveDraft(text);
            }, formulaDraft, Variables(node));
            editor.LostFocus += (_, _) => Session.EndInput();
            var caption = expression.IsPercentage ? L("FormulaPercent") : L("Formula");
            panel.Children.Add(ValueRow(label, new TextBlock { Text = caption, Classes = { "field" } }, actions));
            panel.Children.Add(editor);
            locked.Add(editor);
            if (formulaDraft != null)
            {
                pending = editor;
            }
        }
    }

    private EffectDesignNode ChooseFrame(EffectDesignNode group, StackPanel inspector)
    {
        var children = group.Children;
        var current = children.FirstOrDefault(c => c.Id == inlineFrame) ??
            children.FirstOrDefault(c => Work.Drafts.ContainsKey(c.Id)) ??
            children.FirstOrDefault(c => FormulaKeyframe.Read(c.Text) is { Mode: not "base" }) ?? children[0];
        if (FormulaKeyframe.HoldPercent(group) is { } hold && !children.Any(n => Work.Drafts.ContainsKey(n.Id)))
        {
            var values = Enumerable.Range(0, 20).Select(i => 5m * i).Append(hold).Distinct().Order()
                .Select(v => v.ToString("G29", CultureInfo.CurrentCulture)).ToArray();
            AddChoice(inspector, "FormulaHold", FieldLabel("pause"), values, hold.ToString("G29", CultureInfo.CurrentCulture), value =>
            {
                var active = CurrentNode(group.Id);
                if (FormulaKeyframe.HoldPercent(active) != null && !active.Children.Any(n => Work.Drafts.ContainsKey(n.Id)))
                {
                    Session.ChangeNode(FormulaKeyframe.SetHold(active, decimal.Parse(value, CultureInfo.CurrentCulture)));
                }
                Refresh();
            }, value => value + "%");
        }
        var labels = children.Select((n, i) => FormulaKeyframe.Read(n.Text) is { } frame
            ? $"{i + 1} · {FormulaKeyframe.PropertyName(frame.Property)} · {frame.Progress}" : $"{i + 1} · {n.Text}").ToArray();
        AddChoice(inspector, "FormulaFrame", BlockPalette.Label("at"), labels, labels[children.IndexOf(current)], value =>
        {
            inlineFrame = children[Array.IndexOf(labels, value)].Id;
            Session.EndInput();
            Refresh();
        }, label => label);
        return current;
    }

    private EffectDesignNode CurrentNode(Guid id) => Work.Nodes.Walk().First(n => n.Id == id);

    private void SyncDirective(EffectDesignNode changed)
    {
        if (Session.Selected?.Id == changed.Id && directiveInput is { } line)
        {
            line.Text = changed.Text;
        }
    }

    private IEnumerable<string> Variables(EffectDesignNode node)
    {
        if (node.Kind == "var")
        {
            yield break;
        }
        foreach (var variable in Work.Nodes.Walk().Where(n => n.Kind == "var"))
        {
            if (!Identifier(variable).Success)
            {
                continue;
            }
            var name = Identifier(variable).Value;
            yield return name;
            var fields = EffectDesignScript.GetExpressions(variable.Text);
            if (fields.IsEmpty)
            {
                continue;
            }
            string components;
            try
            {
                components = EffectScriptParameterValue.Parse(fields[0].Text).Kind switch
                {
                    EffectScriptParameterKind.VECTOR2 => "xy",
                    EffectScriptParameterKind.VECTOR3 => "xyz",
                    EffectScriptParameterKind.COLOR => "rgba",
                    _ => ""
                };
            }
            catch (EffectScriptException)
            {
                continue;
            }
            foreach (var component in components)
            {
                yield return name + "." + component;
            }
        }
        yield return "clip.duration";
        yield return "effect.duration";
        yield return "clip.hasKaraoke";
        for (var cursor = node.Id; Work.Nodes.Locate(cursor)?.Parent is { } parentId; cursor = parentId)
        {
            var parent = CurrentNode(parentId);
            if (parent.Kind == "for" && Identifier(parent).Success)
            {
                yield return Identifier(parent).Value;
            }
            if (parent.Kind == "scope" && !node.IsField())
            {
                yield return "group.index";
                yield return "group.count";
                yield return "group.text";
                if (parent.Children.Any(n => n.Text == "unit \"karaoke\"" || n.Text == "unit karaoke" &&
                    !Work.Nodes.Walk().Any(v => v.Kind == "var" && Identifier(v).Value == "karaoke")))
                {
                    yield return "group.start";
                    yield return "group.end";
                    yield return "group.duration";
                }
            }
        }
    }

    private static Border AddChoice(StackPanel panel, string name, string label, string[] keys, string current,
        Action<string> change, Func<string, string>? format = null, Control? detail = null)
    {
        var index = Array.IndexOf(keys, current);
        var input = new ComboBox
        {
            Name = name, HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = keys.Select(format ?? ChoiceLabel).ToArray(),
            SelectedIndex = index
        };
        AutomationProperties.SetName(input, label);
        var field = InspectorField(ValueRow(label, input), detail);
        panel.Children.Add(field);
        input.SelectionChanged += (_, _) =>
        {
            if (input.SelectedIndex is var selected && selected >= 0 && selected != index)
            {
                index = selected;
                change(keys[selected]);
            }
        };
        return field;
    }
}
