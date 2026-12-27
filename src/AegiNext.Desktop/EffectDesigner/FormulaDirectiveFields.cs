using System.Text.RegularExpressions;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private void AddDirectiveFields(EffectDesignNode node, StackPanel controls)
    {
        var text = node.Text;
        var id = Identifier(node);
        if (node.Kind is "effect" or "var" or "for" or "scope" or "segment" && id.Success)
        {
            var name = new TextBox { Name = "FormulaIdentifier", Text = id.Value };
            AutomationProperties.SetName(name, FieldLabel("name"));
            controls.Children.Add(Heading(FieldLabel("name")));
            controls.Children.Add(name);
            name.LostFocus += (_, _) => Session.EndInput();
            name.KeyDown += (_, args) =>
            {
                if (args.Key is Key.Escape or Key.Enter)
                {
                    if (args.Key == Key.Escape)
                    {
                        name.Text = id.Value;
                    }
                    canvas.Focus();
                    args.Handled = true;
                }
            };
            var previous = id.Value;
            name.PropertyChanged += (_, change) =>
            {
                if (change.Property == TextBox.TextProperty && !updating && name.Text != previous)
                {
                    var active = CurrentNode(node.Id);
                    var updated = active.Text.Remove(id.Index, previous.Length).Insert(id.Index, name.Text ?? "");
                    previous = name.Text ?? "";
                    ChangeDirective(active with { Text = updated }, "identifier-" + node.Id);
                }
            };
        }

        var body = text[(text.IndexOf(' ') + 1)..].Trim();
        var slots = EffectDesignScript.GetExpressions(text);
        switch (node.Kind)
        {
            case "short-clip":
                AddChoice(controls, "FormulaPolicy", BlockPalette.Label(node.Kind), ["compress", "reject"], body,
                    value => Change("short-clip " + value));
                break;
            case "order":
                Field(["forward", "reverse"], "forward");
                break;
            case "state":
                Field(["normal", "active", "inactive"], "normal");
                break;
            case "unit":
                Field(["group", "grapheme", "word", "line", "paragraph", "karaoke", "chunk", "split"], "grapheme");
                break;
            case "scope" when id.Success:
                body = text[(id.Index + id.Length)..].Trim();
                Field(["current", "subtitle", "range"], "current");
                break;
            case "segment" when id.Success && slots.Length > 0:
                AddSegmentFields(node, controls, Change);
                break;
            case "for" when id.Success && slots.Length is 2 or 3 && text.EndsWith(')'):
                Toggle("step", slots.Length == 3, enabled =>
                {
                    var active = CurrentNode(node.Id).Text;
                    var parts = EffectDesignScript.GetExpressions(active);
                    Change(enabled ? active[..^1] + ", 1)" : active[..(parts[1].Start + parts[1].Length)] + ")");
                });
                break;
            case "at" when FormulaKeyframe.Read(text) is { } frame:
                var properties = EffectScriptPropertyMetadata.PropertyNames;
                if (!properties.Contains(frame.Property))
                {
                    properties = properties.Add(frame.Property);
                }
                AddChoice(controls, "FormulaProperty", FieldLabel("property"), [.. properties], frame.Property,
                    property => ChangeFrame(f => f.SelectProperty(property)), FormulaKeyframe.PropertyName);
                AddChoice(controls, "FormulaMode", FieldLabel("mode"), frame.Modes, frame.Mode,
                    mode => ChangeFrame(f => f.SelectMode(mode)));
                AddChoice(controls, "FormulaInterpolation", Localization.Get("Workbench.Interpolation"),
                    ["linear", "hold", "ease-in", "ease-out", "ease-in-out", "power"], frame.Interpolation,
                    curve => ChangeFrame(f => f with { Curve = curve == "power" ? "power(2)" : curve }));
                break;
            case "var" when slots.Length > 0:
                var types = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["number"] = "0", ["duration"] = "100ms", ["boolean"] = "true", ["string"] = "\"\"",
                    ["vector2"] = "vec2(0, 0)", ["vector3"] = "vec3(0, 0, 0)", ["color"] = "rgba(1, 1, 1, 1)"
                };
                var type = "";
                try
                {
                    type = EffectScriptParameterValue.Parse(slots[0].Text).Kind.ToString().ToLowerInvariant();
                }
                catch (EffectScriptException)
                {
                    // Choosing a type below also repairs a missing or incomplete constant.
                }
                if (!slots.Any(s => s.Role is "option" or "suggest"))
                {
                    AddChoice(controls, "FormulaType", FieldLabel("type"), [.. types.Keys], type, selection =>
                    {
                        var active = CurrentNode(node.Id).Text;
                        Change(EffectDesignScript.GetExpressions(active)[0].Replace(active, types[selection]));
                    });
                }
                if (!slots.Any(s => s.Role == "label"))
                {
                    controls.Children.Add(ActionButton("+ " + FieldLabel("label"), () =>
                    {
                        var active = CurrentNode(node.Id);
                        Change(active.Text + " label \"" + Identifier(active).Value + "\"");
                    }));
                }
                break;
        }

        void ChangeFrame(Func<FormulaKeyframe, FormulaKeyframe> edit)
        {
            if (FormulaKeyframe.Read(CurrentNode(node.Id).Text) is { } live)
            {
                Change(edit(live).Text);
            }
        }

        void Change(string line)
        {
            if (!Work.Drafts.ContainsKey(node.Id))
            {
                Session.ChangeNode(CurrentNode(node.Id) with { Text = line });
                currentFormula = default;
            }
            Refresh();
        }

        void Field(string[] options, string literal)
        {
            var kind = node.Kind;
            var current = body.Split('(')[0];
            var shadowed = kind == "unit" && Variables(node).Contains("karaoke");
            if (kind == "unit" && body == "\"karaoke\"")
            {
                current = "karaoke";
            }
            else if (!options.Contains(current) || current == "karaoke" && shadowed)
            {
                current = "formula";
            }
            var label = kind == "scope" ? FieldLabel("target") : BlockPalette.Label(kind);
            AddChoice(controls, "FormulaField", label, [.. options, "formula"], current, choice =>
            {
                var value = choice switch
                {
                    "chunk" => "chunk(2)",
                    "split" => "split(\" \")",
                    "range" => "range(1, 1)",
                    "karaoke" when shadowed => "\"karaoke\"",
                    "formula" => "\"" + literal + "\"",
                    _ => choice
                };
                var updated = kind == "scope" ? $"scope {Identifier(CurrentNode(node.Id)).Value} {value}" : kind + " " + value;
                if (choice == "karaoke" && Work.Nodes.Locate(node.Id) is { } location)
                {
                    var stagger = Work.Nodes.Branch(location).FirstOrDefault(child => child.Kind == "stagger");
                    if (stagger != null && !Work.Drafts.ContainsKey(stagger.Id))
                    {
                        // Karaoke starts are already timed, so update both fields in one undoable edit.
                        Session.Edit(Work with
                        {
                            Nodes = Work.Nodes.Update(node.Id, n => n with { Text = updated })
                                .Update(stagger.Id, n => n with { Text = "stagger 0ms" })
                        });
                        Refresh();
                        return;
                    }
                }
                Change(updated);
            });
        }

        void Toggle(string role, bool selected, Action<bool> toggle) =>
            AddToggle(controls, role, FieldLabel(role), selected, toggle);
    }

    private static void AddToggle(Panel panel, string name, string label, bool selected, Action<bool> toggle)
    {
        var check = new CheckBox { Name = "Formula_" + name, Content = label, IsChecked = selected, HorizontalAlignment = HorizontalAlignment.Left };
        check.Click += (_, _) => toggle(check.IsChecked == true);
        panel.Children.Add(check);
    }

    private void AddSegmentFields(EffectDesignNode node, StackPanel controls, Action<string> change)
    {
        var source = EffectDesignScript.GetExpressions(node.Text);
        var mode = source[0].Role == "duration" ? "fixed" : "flex";
        var modifier = mode == "fixed" ? "repeat" : "cycle";
        var pingpong = Regex.IsMatch(node.Text, @"\s+pingpong(?:\s|$)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        var hasModifier = source.Any(slot => slot.Role == modifier);
        AddChoice(controls, "FormulaTime", FieldLabel("time"), ["fixed", "flex"], mode,
            value => Update(value, false, pingpong));
        var toggles = new WrapPanel();
        AddToggle(toggles, modifier, FieldLabel(modifier), hasModifier,
            enabled => Update(mode, enabled, pingpong && (mode == "fixed" || enabled)));
        AddToggle(toggles, "pingpong", ChoiceLabel("pingpong"), pingpong, enabled => Update(mode, hasModifier, enabled));
        controls.Children.Add(toggles);

        void Update(string target, bool include, bool returns)
        {
            var active = CurrentNode(node.Id);
            var slots = EffectDesignScript.GetExpressions(active.Text);
            if (slots.IsEmpty)
            {
                return;
            }
            var amount = target == mode ? slots[0].Text : target == "fixed" ? "300ms" : "1";
            var line = $"segment {Identifier(active).Value} {target} {amount}";
            if (target == "fixed" && include)
            {
                line += " repeat " + (slots.FirstOrDefault(s => s.Role == "repeat").Text ?? "2");
            }
            if (target == "flex" && (include || returns))
            {
                line += " cycle " + (slots.FirstOrDefault(s => s.Role == "cycle").Text ?? "300ms");
            }
            change(returns ? line + " pingpong" : line);
        }
    }
}
