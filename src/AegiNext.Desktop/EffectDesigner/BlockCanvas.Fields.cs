using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AegiNext.Desktop.EffectDesigner;

public sealed partial class BlockCanvas
{
    private const double FIELD_LEFT = 114;
    private const double FIELD_ROW_WIDTH = 480;
    private const double FIELD_GAP = 5;
    private const double VALUE_PADDING = 7;
    private const double CHEVRON_SPACE = 19;
    private static readonly IBrush fieldFill = new ImmutableSolidColorBrush(Color.FromArgb(88, 5, 12, 29));
    private static readonly IBrush hotFill = new ImmutableSolidColorBrush(Color.FromArgb(128, 5, 12, 29));
    private readonly Dictionary<Guid, List<(Rect Box, BlockField Field, string Caption, BlockComponentBadge Badge)>> inputs = [];
    private readonly Dictionary<(string Text, double Size), double> measurements = [];
    private (Guid Id, string Key)? hover;
    private bool karaokeVariable;
    private readonly Cursor editCursor = new(StandardCursorType.Ibeam);
    private readonly Cursor chooseCursor = new(StandardCursorType.Hand);

    internal event Action<Guid, BlockField, BlockComponentBadge>? EditField;

    private void PrepareFields()
    {
        inputs.Clear();
        measurements.Clear();
        karaokeVariable = work.Nodes.Any(node => node.Kind == "var" && BlockFields.Identifier(node).Value == "karaoke");
    }

    private double Measure(string text, double size = 12)
    {
        if (!measurements.TryGetValue((text, size), out var result))
        {
            using var layout = WorkbenchTextFormatting.CreateLayout(this, text, size, Brushes.White);
            result = Math.Ceiling(layout.WidthIncludingTrailingWhitespace);
            measurements[(text, size)] = result;
        }
        return result;
    }

    private BlockComponentBadge BadgeFor(BlockField field, IBrush background)
    {
        if (field.Component is { } axis)
        {
            return new(axis, BlockComponentBadge.AXIS_WIDTH, BlockComponentBadge.ColorFor(axis));
        }

        var label = field.Key switch
        {
            "name" when field.HasCustomOption => Localization.Get("Workbench.Name"),
            "progress" => Localization.Get("EffectDesigner.Badge.Progress"),
            "policy" => Localization.Get("EffectDesigner.Badge.Policy"),
            "unit" => Localization.Get("EffectDesigner.Badge.Unit"),
            "order" => Localization.Get("EffectDesigner.Badge.Order"),
            "state" => Localization.Get("EffectDesigner.Badge.State"),
            "time" => Localization.Get("EffectDesigner.Badge.Timing"),
            "pingpong" => Localization.Get("EffectDesigner.Badge.Direction"),
            "property" => Localization.Get("Workbench.Property"),
            "mode" => Localization.Get("EffectDesigner.Badge.Mode"),
            "target" => Localization.Get("EffectDesigner.Badge.Target"),
            "type" => Localization.Get("EffectDesigner.Badge.Type"),
            "delay" or "stagger" => BlockFields.FieldLabel("duration"),
            _ => field.Label
        };
        var badgeWidth = Math.Min(Measure(label, BlockComponentBadge.FONT_SIZE) + 10, 110);
        return new(label, badgeWidth, background);
    }

    private Rect LayoutFields(EffectDesignNode node, double left, double top)
    {
        var fields = BlockFields.Read(node, karaokeVariable);
        var boxes = inputs[node.Id] = [];
        if (fields.Length == 0)
        {
            return new Rect(left, top, WIDTH, 36);
        }
        var background = BlockComponentBadge.ParameterFor(Hue(node.Kind));
        var available = Math.Clamp((Bounds.Width - 32) / .94 - left - FIELD_LEFT - 8, WIDTH - FIELD_LEFT - 8, FIELD_ROW_WIDTH);
        var components = fields.Count(f => f.Component != null);
        var componentWidth = 0d;
        foreach (var element in fields)
        {
            var field = element;
            if (node.Kind == "effect" && field.Key == "name" && (field.Value.StartsWith("design-", StringComparison.Ordinal) ||
                field.Value.StartsWith("effect-", StringComparison.Ordinal)) &&
                Guid.TryParseExact(field.Value.AsSpan(7), "N", out _))
            {
                field = field with { Key = "workName", Value = work.Name, Label = Localization.Get("Workbench.Name") };
            }
            var label = field.Display(field.Value);
            if (work.Drafts.TryGetValue(node.Id, out var draft) && draft.StartsWith("slot:" + field.Key + "\n", StringComparison.Ordinal))
            {
                label = draft[(draft.IndexOf('\n') + 1)..];
            }
            var badge = BadgeFor(field, background);
            var choice = field.Options.Length > 0;
            var padding = VALUE_PADDING + (choice ? CHEVRON_SPACE : VALUE_PADDING);
            var size = badge.Width + Math.Clamp(Measure(label) + padding, choice ? 38 : 30, fields.Length == 1 ? 212 : 163);
            if (field.Component != null)
            {
                size = Math.Min(size, (available + FIELD_GAP) / components - FIELD_GAP);
                componentWidth += size + FIELD_GAP;
            }
            boxes.Add((new(0, 0, size, 26), field, label, badge));
        }

        var rowStart = left + FIELD_LEFT;
        var x = rowStart;
        var y = top + 5;
        var right = left + WIDTH;
        for (var i = 0; i < boxes.Count; i++)
        {
            var (box, field, caption, badge) = boxes[i];
            var required = box.Width;
            if (field.Component != null && componentWidth > 0)
            {
                required = componentWidth - FIELD_GAP;
                componentWidth = 0;
            }
            if (x > rowStart && (x + required > rowStart + available || field.Key is "suggest1" or "option1"))
            {
                x = rowStart;
                y += 30;
            }
            boxes[i] = (new(new Point(x, y), box.Size), field, caption, badge);
            x += box.Width + FIELD_GAP;
            right = Math.Max(right, x + 3);
        }
        return new Rect(left, top, right - left, y + 31 - top);
    }

    private void DrawFields(DrawingContext context, EffectDesignNode node, Rect box)
    {
        if (!inputs.TryGetValue(node.Id, out var fields) || fields.Count == 0)
        {
            var value = node.Kind == "group" ? node.Children.Length.ToString() : node.Text;
            Caption(context, value, new(box.X + FIELD_LEFT, box.Y, box.Width - FIELD_LEFT - 10, box.Height), Brushes.White, 12);
            return;
        }
        foreach (var (slot, field, caption, badge) in fields)
        {
            var choice = field.Options.Length > 0;
            var hot = hover == (node.Id, field.Key);
            context.DrawRectangle(hot ? hotFill : fieldFill, null, slot, 5, 5);
            var area = new Rect(slot.X, slot.Y, badge.Width, slot.Height);
            context.DrawRectangle(badge.Background, null, new RoundedRect(area, new CornerRadius(5, 0, 0, 5)));
            using var layout = WorkbenchTextFormatting.CreateLayout(this, badge.Label, BlockComponentBadge.FONT_SIZE,
                BlockComponentBadge.Ink, maximumWidth: area.Width - 8);
            layout.Draw(context, new Point(area.Center.X - layout.Width / 2, area.Center.Y - layout.Height / 2));
            var text = slot.Deflate(new Thickness(badge.Width + VALUE_PADDING, 0, choice ? CHEVRON_SPACE : VALUE_PADDING, 0));
            if (hot)
            {
                context.DrawRectangle(null, new Pen(Brushes.White), slot, 5, 5);
            }
            Caption(context, caption.Length == 0 ? "…" : caption, text, Brushes.White, 12);
            if (choice)
            {
                var tip = new Point(slot.Right - 11, slot.Center.Y + 2);
                var pen = new Pen(Brushes.White, 1.3);
                context.DrawLine(pen, tip - new Vector(3.5, 3.5), tip);
                context.DrawLine(pen, tip, tip + new Vector(3.5, -3.5));
            }
        }
    }

    internal Rect NodeBounds(Guid id) => rows.First(row => row.Node?.Id == id).Box.TransformToAABB(transform);

    internal Rect InsertionBounds(DesignSlot slot) =>
        rows.Last(row => row.Node == null && row.Slot == slot).Box.TransformToAABB(transform);

    internal Rect? FieldBounds(Guid id, string key)
    {
        if (inputs.TryGetValue(id, out var items))
        {
            foreach (var item in items)
            {
                if (item.Field.Key == key)
                {
                    return item.Box.TransformToAABB(transform);
                }
            }
        }
        return null;
    }

    internal void OpenField(Guid id, string? key = null, int step = 0)
    {
        if (!inputs.TryGetValue(id, out var items) || items.Count == 0)
        {
            return;
        }
        var index = key == null ? 0 : items.FindIndex(item => item.Field.Key == key);
        if (index >= 0)
        {
            var (_, field, _, badge) = items[(index + step + items.Count) % items.Count];
            EditField?.Invoke(id, field, badge);
        }
    }

    private (Guid Id, BlockField Field)? FieldAt(Point point)
    {
        var world = transform.Invert().Transform(point);
        foreach (var row in rows)
        {
            if (row.Box.Top > world.Y)
            {
                break;
            }
            if (row.Node is { } node && row.Box.Contains(world))
            {
                foreach (var (box, field, _, _) in inputs[node.Id])
                {
                    if (box.Contains(world))
                    {
                        return (node.Id, field);
                    }
                }
            }
        }
        return null;
    }

    private void HoverField(Point? point)
    {
        var item = point is { } p ? FieldAt(p) : null;
        (Guid, string)? next = item is { } hit ? (hit.Id, hit.Field.Key) : null;
        if (next != hover)
        {
            hover = next;
            Cursor = item is { } active ? active.Field.Options.Length == 0 ? editCursor : chooseCursor : null;
            ToolTip.SetTip(this, item is { } value ? value.Field.Label + " · " + value.Field.Display(value.Field.Value) : null);
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        HoverField(null);
        base.OnPointerExited(e);
    }
}
