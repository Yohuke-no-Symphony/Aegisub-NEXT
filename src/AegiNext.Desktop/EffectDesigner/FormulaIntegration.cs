using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private Guid? inlineFrame;
    private (Guid Node, int Index) currentFormula;

    partial void AddFormulaControls(EffectDesignNode node, StackPanel inspector)
    {
        if (node.Kind == "group")
        {
            if (node.VersionId != null || node.Children.IsEmpty || node.Children.Any(n => n.Kind != "at"))
            {
                return;
            }
            node = ChooseFrame(node, inspector);
        }

        var controls = new StackPanel { Spacing = 5, IsEnabled = !Work.Drafts.ContainsKey(node.Id) };
        inspector.Children.Add(controls);
        AddDirectiveFields(node, controls);
        var slots = EffectDesignScript.GetExpressions(node.Text);
        if (slots.IsEmpty || node.Text == "unit karaoke" && !Variables(node).Contains("karaoke"))
        {
            return;
        }

        var draft = Work.Drafts.GetValueOrDefault(node.Id);
        var index = currentFormula.Node == node.Id ? currentFormula.Index : DefaultSlot(slots);
        if (draft != null && draft.IndexOf('\n') is var split && split > 0 &&
            int.TryParse(draft.AsSpan(0, split), CultureInfo.InvariantCulture, out var restored))
        {
            index = restored;
            draft = draft[(split + 1)..];
        }
        index = Math.Clamp(index, 0, slots.Length - 1);
        var slot = slots[index];
        if (slots.Length > 1)
        {
            var labels = slots.Select((s, i) =>
            {
                var name = FieldLabel(s.Role);
                if (slots.Count(other => other.Role == s.Role) > 1)
                {
                    var position = slots.Take(i).Count(other => other.Role == s.Role);
                    name += " " + (s.Role == "value" && position < 3 ? "XYZ"[position].ToString() : (position + 1).ToString(CultureInfo.CurrentCulture));
                }
                return name;
            }).ToArray();
            AddChoice(controls, "FormulaSlot", L("Formula"), labels, labels[index], choice =>
            {
                currentFormula = (node.Id, Array.IndexOf(labels, choice));
                Session.EndInput();
                Refresh();
            }, label => label);
        }
        else
        {
            inspector.Children.Add(Heading(FieldLabel(slot.Role)));
        }

        var field = $"formula-{node.Id}-{index}";
        var editor = new FormulaEditor(slot.Text, Commit, Validate, Draft, draft, Variables(node));
        editor.LostFocus += (_, _) => Session.EndInput();
        inspector.Children.Add(editor);

        EffectDesignNode Replace(string formula)
        {
            var active = CurrentNode(node.Id);
            var live = EffectDesignScript.GetExpressions(active.Text);
            if (index >= live.Length || live[index].Role != slot.Role)
            {
                throw new EffectScriptException(L("DraftIssue"));
            }
            return active with { Text = live[index].Replace(active.Text, formula) };
        }

        string? Validate(string formula)
        {
            // Evaluate edits in the actual branch and parameter environment. An unrelated incomplete
            // statement must not prevent fixing the selected line.
            var changed = Replace(formula);
            var map = ImmutableDictionary<int, Guid>.Empty;
            try
            {
                _ = EffectDesignScript.Export(Work.Nodes.Update(node.Id, _ => changed), out map);
            }
            catch (EffectScriptException error)
            {
                return map.GetValueOrDefault(error.Line) == node.Id ? error.Message : null;
            }
            return null;
        }

        void Commit(string formula)
        {
            controls.IsEnabled = true;
            var changed = Replace(formula);
            if (Session.Selected is { Kind: "group" } group && slot.Role == "value" &&
                FormulaKeyframe.HoldPercent(group) > 0 && (group.Children[1].Id == node.Id || group.Children[2].Id == node.Id))
            {
                // The two ends of a generated plateau share a value until edited independently on the child canvas.
                var other = group.Children[group.Children[1].Id == node.Id ? 2 : 1];
                var mirror = FormulaKeyframe.Read(other.Text)! with { Value = FormulaKeyframe.Read(changed.Text)!.Value };
                Session.Edit(Work with
                {
                    Nodes = Work.Nodes.Update(node.Id, _ => changed).Update(other.Id, n => n with { Text = mirror.Text }),
                    Drafts = Work.Drafts.Remove(node.Id)
                }, field);
            }
            else
            {
                ChangeDirective(changed, field);
            }
        }

        void Draft(string? text)
        {
            controls.IsEnabled = text == null;
            var drafts = text == null ? Work.Drafts.Remove(node.Id) :
                Work.Drafts.SetItem(node.Id, index.ToString(CultureInfo.InvariantCulture) + "\n" + text);
            Session.Edit(Work with { Drafts = drafts }, field);
        }
    }

    private static int DefaultSlot(ImmutableArray<EffectScriptFormulaSlot> slots)
    {
        var first = slots.FirstOrDefault(s => s.Role == "value" && s.Text != "0");
        return first.Role == null ? 0 : slots.IndexOf(first);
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

    private void ChangeDirective(EffectDesignNode changed, string? field = null)
    {
        Session.ChangeNode(changed, field);
        if (Session.Selected?.Id == changed.Id &&
            Part<StackPanel>("Inspector").Children.OfType<TextBox>().FirstOrDefault(b => b.Name == "BlockText") is { } line)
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

    private static string FieldLabel(string key) => key is "delay" or "stagger" or "order" or "state" or "unit"
        ? BlockPalette.Label(key) : L("Field." + key);

    private static string ChoiceLabel(string key) => key switch
    {
        "linear" => Localization.Get("Workbench.Linear"),
        "hold" => Localization.Get("Workbench.Hold"),
        "ease-in" => Localization.Get("Workbench.EaseIn"),
        "ease-out" => Localization.Get("Workbench.EaseOut"),
        "normal" => Localization.Get("Workbench.VisualState.Normal"),
        "active" => Localization.Get("Workbench.VisualState.Active"),
        "inactive" => Localization.Get("Workbench.VisualState.Inactive"),
        "formula" => L("Formula"),
        _ => L("Choice." + key)
    };

    private static void AddChoice(StackPanel panel, string name, string label, string[] keys, string current,
        Action<string> change, Func<string, string>? format = null)
    {
        var index = Array.IndexOf(keys, current);
        var input = new ComboBox
        {
            Name = name, HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = keys.Select(format ?? ChoiceLabel).ToArray(),
            SelectedIndex = index
        };
        AutomationProperties.SetName(input, label);
        panel.Children.Add(Heading(label));
        panel.Children.Add(input);
        input.SelectionChanged += (_, _) =>
        {
            if (input.SelectedIndex is var selected && selected >= 0 && selected != index)
            {
                change(keys[selected]);
            }
        };
    }

    private static Group Identifier(EffectDesignNode node) =>
        Regex.Match(node.Text, @"^\S+\s+""?(?<id>[A-Za-z0-9._-]+)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking).Groups["id"];
}
