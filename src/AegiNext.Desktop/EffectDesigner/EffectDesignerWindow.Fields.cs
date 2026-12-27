using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private Action<bool>? finishInput;

    private void OpenField(Guid id, BlockField field, Rect bounds)
    {
        finishInput?.Invoke(true);
        var workId = Work.WorkId;
        if (Session.Selected is not { } node || node.Id != id)
        {
            return;
        }
        var prefix = "slot:" + field.Key + "\n";
        var draft = Work.Drafts.GetValueOrDefault(id);
        if (draft != null && !draft.StartsWith(prefix, StringComparison.Ordinal))
        {
            Session.Notify(L("DraftIssue"));
            return;
        }

        var layer = Part<Canvas>("FieldLayer");
        var options = field.Options;
        var active = true;
        var original = node.Text;
        var text = draft == null ? field.Value : draft[prefix.Length..];
        if (options.Length != 0)
        {
            var combo = new ComboBox
            {
                Name = "InlineChoice",
                ItemsSource = options.Select(field.Display).ToArray(),
                SelectedIndex = Array.IndexOf(options, field.Value),
                MaxDropDownHeight = 320
            };
            Mount(combo, Math.Max(bounds.Width, 150));
            finishInput = _ => Close(combo);
            combo.DropDownClosed += (_, _) =>
            {
                if (!active)
                {
                    return;
                }
                var index = combo.SelectedIndex;
                Close(combo);
                if (index >= 0)
                {
                    Submit(options[index]);
                }
                canvas.Focus();
            };
            combo.IsDropDownOpen = true;
            return;
        }

        var input = new TextBox
        {
            Name = "InlineValue", Text = text, PlaceholderText = field.Label, AcceptsReturn = false,
            Padding = new Thickness(7, 3), VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        if (field.Component is { } axis)
        {
            input.InnerLeftContent = BlockComponentBadge.Create(axis);
            input.PlaceholderText = "";
            input.Padding = new Thickness(5, 0, 4, 0);
            input.FontSize = 12;
            input.MinWidth = 0;
            input.MinHeight = 0;
        }
        Mount(input, field.Component == null ? Math.Max(bounds.Width, text.Length > 9 ? 200 : 96) : bounds.Width);
        input.SelectAll();
        finishInput = commit =>
        {
            if (!active)
            {
                return;
            }
            var raw = input.Text ?? "";
            Close(input);
            if (commit)
            {
                Submit(raw);
            }
            else if (draft != null && workId == Work.WorkId && Work.Drafts.GetValueOrDefault(id) == draft)
            {
                Session.Edit(Work with { Drafts = Work.Drafts.Remove(id) });
                Refresh();
            }
        };
        input.LostFocus += (_, _) =>
        {
            if (active)
            {
                finishInput?.Invoke(true);
            }
        };
        input.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape or Key.Tab))
            {
                return;
            }
            e.Handled = true;
            finishInput?.Invoke(e.Key != Key.Escape);
            canvas.Focus();
            if (e.Key == Key.Tab && !Work.Drafts.ContainsKey(id))
            {
                canvas.OpenField(id, field.Key, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
            }
        }, RoutingStrategies.Tunnel);

        void Mount(Control control, double width)
        {
            width = Math.Min(width, canvas.Bounds.Width);
            var height = field.Component == null ? 32 : bounds.Height;
            var scale = field.Component == null ? 1 : canvas.View.Zoom;
            if (scale != 1)
            {
                control.RenderTransformOrigin = RelativePoint.TopLeft;
                control.RenderTransform = new ScaleTransform(scale, scale);
            }
            control.Width = width / scale;
            control.Height = height / scale;
            Canvas.SetLeft(control, Math.Clamp(bounds.X, 0, Math.Max(0, canvas.Bounds.Width - width)));
            Canvas.SetTop(control, Math.Clamp(bounds.Center.Y - height / 2, 0, Math.Max(0, canvas.Bounds.Height - height)));
            AutomationProperties.SetName(control, field.Label);
            layer.Children.Add(control);
            control.Focus();
        }

        void Close(Control control)
        {
            active = false;
            finishInput = null;
            layer.Children.Remove(control);
        }

        void Submit(string value)
        {
            if (closed || Work.WorkId != workId || Work.Nodes.Walk().FirstOrDefault(n => n.Id == id)?.Text != original ||
                value == field.Value && draft == null)
            {
                return;
            }
            if (field.Key == "workName")
            {
                Session.Edit(Work with { Name = value });
                Refresh();
                return;
            }
            if (options.Length == 0 && value != field.Value)
            {
                var next = node with { Text = field.Replace(value) };
                if (value.Trim().Length == 0 && field.Key is not ("repeat" or "cycle" or "step" or "label") ||
                    HasFieldError(next))
                {
                    Session.Edit(Work with { Drafts = Work.Drafts.SetItem(id, prefix + value) });
                    Refresh();
                    return;
                }
            }
            ApplyField(node, field, value);
        }
    }

    private bool HasFieldError(EffectDesignNode node)
    {
        var map = System.Collections.Immutable.ImmutableDictionary<int, Guid>.Empty;
        try
        {
            EffectDesignScript.Export(Work.Nodes.Update(node.Id, _ => node), out map);
            return false;
        }
        catch (EffectScriptException ex)
        {
            return !map.TryGetValue(ex.Line, out var error) || error == node.Id;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or OverflowException)
        {
            return true;
        }
    }

    private void ApplyField(EffectDesignNode node, BlockField field, string value)
    {
        var updated = node with { Text = field.Replace(value) };
        var nodes = Work.Nodes.Update(node.Id, _ => updated);
        if (field.Key == "unit" && value == "karaoke" && Work.Nodes.Locate(node.Id) is { } location &&
            Work.Nodes.Branch(location).FirstOrDefault(child => child.Kind == "stagger") is { } stagger &&
            !Work.Drafts.ContainsKey(stagger.Id))
        {
            // Karaoke already supplies each group's start time.
            nodes = nodes.Update(stagger.Id, n => n with { Text = "stagger 0ms" });
        }
        Session.Edit(Work with { Nodes = nodes, Drafts = Work.Drafts.Remove(node.Id) });
        currentFormula = default;
        Refresh();
    }

    private void ReopenDraft()
    {
        if (Session.Selected is { } node && Work.Drafts.TryGetValue(node.Id, out var raw) &&
            raw.StartsWith("slot:", StringComparison.Ordinal) && raw.IndexOf('\n') is var end && end > 5)
        {
            canvas.OpenField(node.Id, raw[5..end]);
        }
    }
}
