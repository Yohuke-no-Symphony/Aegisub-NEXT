using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AegiNext.Desktop.EffectDesigner;

public sealed partial class BlockCanvas
{
    private const double FIELD_LEFT = 114;
    private readonly Dictionary<Guid, List<(Rect Box, BlockField Field, string Caption)>> inputs = [];
    private readonly Dictionary<string, double> measurements = [];
    private (Guid Id, string Key)? hover;
    private bool karaokeVariable;
    private readonly Cursor editCursor = new(StandardCursorType.Ibeam);
    private readonly Cursor chooseCursor = new(StandardCursorType.Hand);

    internal event Action<Guid, BlockField, Rect>? EditField;

    private void PrepareFields()
    {
        inputs.Clear();
        measurements.Clear();
        karaokeVariable = work.Nodes.Any(node => node.Kind == "var" && BlockFields.Identifier(node).Value == "karaoke");
    }

    private double Measure(string text)
    {
        if (!measurements.TryGetValue(text, out var result))
        {
            using var layout = WorkbenchTextFormatting.CreateLayout(this, text, 12, Brushes.White);
            result = Math.Ceiling(layout.WidthIncludingTrailingWhitespace);
            measurements[text] = result;
        }
        return result;
    }

    private Rect LayoutFields(EffectDesignNode node, double left, double top)
    {
        var fields = BlockFields.Read(node, karaokeVariable);
        var boxes = inputs[node.Id] = [];
        var x = left + FIELD_LEFT;
        var y = top + 5;
        var right = left + WIDTH;
        foreach (var element in fields)
        {
            var field = element;
            if (node.Kind == "effect" && field.Key == "name" && field.Value.StartsWith("design-", StringComparison.Ordinal) &&
                Guid.TryParseExact(field.Value.AsSpan(7), "N", out _))
            {
                field = field with { Key = "workName", Value = work.Name, Label = BlockPalette.Label(node.Kind) };
            }
            var label = field.Display(field.Value);
            if (work.Drafts.TryGetValue(node.Id, out var draft) && draft.StartsWith("slot:" + field.Key + "\n", StringComparison.Ordinal))
            {
                label = draft[(draft.IndexOf('\n') + 1)..];
            }
            var inset = field.Options.Length > 0 ? 31 : 18;
            var size = field.Component == null
                ? Math.Clamp(Measure(label) + inset, 38, fields.Length == 1 ? 212 : 163)
                : BlockComponentBadge.WIDTH + Math.Clamp(Measure(label) + 16, 32, 145);
            if (x > left + FIELD_LEFT && x + size > left + 524)
            {
                x = left + FIELD_LEFT;
                y += 30;
            }
            boxes.Add((new(x, y, size, 26), field, label));
            x += size + 5;
            right = Math.Max(right, x + 3);
        }
        return new Rect(left, top, right - left, y + 31 - top);
    }

    private void DrawFields(DrawingContext context, EffectDesignNode node, Rect box, BlockVersion? version)
    {
        if (!inputs.TryGetValue(node.Id, out var fields) || fields.Count == 0)
        {
            var value = node.Kind == "group"
                ? version == null ? node.Children.Length.ToString() : "v" + version.Version
                : node.Text;
            Caption(context, value, new(box.X + FIELD_LEFT, box.Y, box.Width - FIELD_LEFT - 10, box.Height), Brushes.White, 12);
            return;
        }
        foreach (var (slot, field, caption) in fields)
        {
            var choice = field.Options.Length > 0;
            var hot = hover == (node.Id, field.Key);
            var fill = new SolidColorBrush(Color.FromArgb((byte)(hot ? 128 : 78), 5, 12, 29));
            context.DrawRectangle(fill, null, slot, 5, 5);
            var text = slot.Deflate(new Thickness(9, 0, choice ? 20 : 9, 0));
            if (field.Component is { } axis)
            {
                var badge = new Rect(slot.X, slot.Y, BlockComponentBadge.WIDTH, slot.Height);
                var shape = new RoundedRect(badge, new CornerRadius(5, 0, 0, 5));
                context.DrawRectangle(BlockComponentBadge.ColorFor(axis), null, shape);
                using var layout = WorkbenchTextFormatting.CreateLayout(this, axis, 11, BlockComponentBadge.Ink);
                layout.Draw(context, new Point(badge.Center.X - layout.Width / 2, badge.Center.Y - layout.Height / 2));
                text = slot.Deflate(new Thickness(BlockComponentBadge.WIDTH + 8, 0, 8, 0));
            }
            if (hot)
            {
                context.DrawRectangle(null, new Pen(Brushes.White, 1), slot, 5, 5);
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
            var (box, field, _) = items[(index + step + items.Count) % items.Count];
            EditField?.Invoke(id, field, box.TransformToAABB(transform));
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
                foreach (var (box, field, _) in inputs[node.Id])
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
