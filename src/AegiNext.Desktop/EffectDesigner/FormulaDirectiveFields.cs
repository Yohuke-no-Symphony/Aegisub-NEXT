using AegiNext.Application.EffectDesigns;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using static AegiNext.Desktop.EffectDesigner.BlockFields;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    private Border? AddDirectiveFields(EffectDesignNode node, StackPanel controls,
        Dictionary<string, (string Label, CheckBox Check)> switches)
    {
        Border? interpolation = null;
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
                }, segmentName.Display, name);
            }
            else
            {
                controls.Children.Add(InspectorField(ValueRow(FieldLabel("name"), name)));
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

        foreach (var field in fields)
        {
            if (field.Key == "pingpong")
            {
                AddToggle(field.Key, ChoiceLabel("pingpong"), field.Value == "pingpong",
                    enabled => Change(field.Key, enabled ? "pingpong" : "once"));
            }
            else if (field.Key is "step" or "repeat" or "cycle")
            {
                var initial = field.Key switch { "repeat" => "2", "cycle" => "300ms", _ => "1" };
                AddToggle(field.Key, field.Label, field.Value.Length > 0,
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
                var choice = AddChoice(controls, name, field.Label, field.Options, field.Value, value => Change(field.Key, value),
                    field.Key == "mode" ? mode => L("ValueMode." + mode) : field.Display);
                if (field.Key == "curve")
                {
                    interpolation = choice;
                }
            }
        }
        return interpolation;

        void AddToggle(string name, string label, bool selected, Action<bool> toggle)
        {
            var check = new CheckBox { Name = "Formula_" + name, IsChecked = selected, HorizontalAlignment = HorizontalAlignment.Right };
            AutomationProperties.SetName(check, label);
            ToolTip.SetTip(check, label);
            check.Click += (_, _) => toggle(check.IsChecked == true);
            switches.Add(name, (label, check));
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
}
