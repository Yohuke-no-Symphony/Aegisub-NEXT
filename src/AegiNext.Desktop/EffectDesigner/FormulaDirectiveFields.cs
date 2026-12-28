using AegiNext.Application.EffectDesigns;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using static AegiNext.Desktop.EffectDesigner.BlockFields;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    private void AddDirectiveFields(EffectDesignNode node, StackPanel controls)
    {
        var shadowed = node.Kind == "unit" && Variables(node).Contains("karaoke");
        var fields = Read(node, shadowed);
        var id = Identifier(node);
        if (node.Kind is "effect" or "var" or "for" or "scope" or "segment" && id.Success)
        {
            var name = new TextBox { Name = "FormulaIdentifier", Text = id.Value };
            AutomationProperties.SetName(name, FieldLabel("name"));
            if (node.Kind == "segment" && fields.FirstOrDefault() is { Key: "name" } segmentName)
            {
                name.IsVisible = false;
                AddChoice(controls, "FormulaSegmentName", segmentName.Label, segmentName.Options, segmentName.Value, value =>
                {
                    if (value.Length > 0)
                    {
                        Change(segmentName.Key, value);
                        return;
                    }
                    name.IsVisible = true;
                    name.Focus();
                    name.SelectAll();
                }, segmentName.Display);
                controls.Children.Add(name);
            }
            else
            {
                controls.Children.Add(ValueRow(FieldLabel("name"), name));
            }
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
                    var changed = active with { Text = updated };
                    Session.ChangeNode(changed, "identifier-" + node.Id);
                    SyncDirective(changed);
                }
            };
        }

        var toggles = new WrapPanel { ItemSpacing = 16, LineSpacing = 4 };
        foreach (var field in fields)
        {
            if (field.Key == "pingpong")
            {
                AddToggle(toggles, field.Key, ChoiceLabel("pingpong"), field.Value == "pingpong",
                    enabled => Change(field.Key, enabled ? "pingpong" : "once"));
            }
            else if (field.Key is "step" or "repeat" or "cycle")
            {
                var initial = field.Key switch { "repeat" => "2", "cycle" => "300ms", _ => "1" };
                AddToggle(toggles, field.Key, field.Label, field.Value.Length > 0,
                    enabled => Change(field.Key, enabled ? initial : ""));
            }
            else if (field.Key == "label" && field.Value.Length == 0)
            {
                controls.Children.Add(ActionButton("+ " + field.Label, () => Change(field.Key, Identifier(CurrentNode(node.Id)).Value)));
            }
            else if (field.Key != "name" && field.Options.Length > 0)
            {
                var name = field.Key switch
                {
                    "policy" => "FormulaPolicy",
                    "property" => "FormulaProperty",
                    "mode" => "FormulaMode",
                    "curve" => "FormulaInterpolation",
                    "type" => "FormulaType",
                    "time" => "FormulaTime",
                    _ => "FormulaField"
                };
                AddChoice(controls, name, field.Label, field.Options, field.Value, value => Change(field.Key, value),
                    field.Key == "mode" ? mode => L("ValueMode." + mode) : field.Display);
            }
        }
        if (toggles.Children.Count > 0)
        {
            controls.Children.Add(toggles);
        }

        void Change(string key, string value)
        {
            var active = CurrentNode(node.Id);
            var live = Read(active, shadowed).FirstOrDefault(f => f.Key == key);
            if (live == null || Work.Drafts.ContainsKey(node.Id))
            {
                Refresh();
                return;
            }
            ApplyField(active, live, value);
        }
    }

    private static void AddToggle(Panel panel, string name, string label, bool selected, Action<bool> toggle)
    {
        var check = new CheckBox { Name = "Formula_" + name, Content = label, IsChecked = selected, HorizontalAlignment = HorizontalAlignment.Left };
        check.Click += (_, _) => toggle(check.IsChecked == true);
        panel.Children.Add(check);
    }
}
