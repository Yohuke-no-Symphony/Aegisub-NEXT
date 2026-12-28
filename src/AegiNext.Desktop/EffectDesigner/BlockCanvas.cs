using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Styling;
using AegiNext.Desktop.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AegiNext.Desktop.EffectDesigner;

public sealed partial class BlockCanvas : Control
{
    private const double WIDTH = 336;
    private const double INDENT = 22;
    private readonly List<(EffectDesignNode? Node, Rect Box, DesignSlot Slot, double Bottom, string Label)> rows = [];
    private EffectDesignDocument work = new();
    private Guid? problem;
    private Guid? currentRoot;
    private string? language;
    private Point start;
    private Point previous;
    private EffectDesignNode? moving;
    private IPointer? pointer;
    private bool dragged;
    private (DesignSlot Slot, Point Anchor)? insertion;
    private bool fit = true;
    private double width;
    private double height;
    private Matrix transform = Matrix.Identity;
    private double zoom = 1;
    private Vector pan;

    internal event Action<Guid>? Pick;
    internal event Action<Guid>? Toggle;
    internal event Action<Guid>? Enter;
    internal event Action<EffectDesignNode, DesignSlot>? DropBlock;
    internal event Action<DesignSlot>? AddHere;
    internal event Action? ViewChanged;
    internal int Percent => (int)Math.Round(zoom * 100);
    internal (double Zoom, Vector Pan, bool Fit) View => (zoom, pan, fit);

    public BlockCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    internal void Restore((double Zoom, Vector Pan, bool Fit) view)
    {
        (zoom, pan, fit) = view;
        LayoutView();
    }

    internal void Show(EffectDesignDocument document, Guid? root, Guid? issue)
    {
        Cancel();
        problem = issue;
        if (work.Nodes == document.Nodes && work.Collapsed == document.Collapsed && work.Drafts == document.Drafts &&
            work.Name == document.Name && currentRoot == root && language == Localization.CurrentLanguageID)
        {
            work = document;
            InvalidateVisual();
            return;
        }
        currentRoot = root;
        language = Localization.CurrentLanguageID;
        work = document;
        LayoutRows();
    }

    private void LayoutRows()
    {
        rows.Clear();
        PrepareFields();
        width = height = 0;
        if (currentRoot is { } id && work.Nodes.Walk().FirstOrDefault(n => n.Id == id) is { } current)
        {
            Contents(current, 0);
        }
        else
        {
            Branch(work.Nodes, null, false, 0);
        }
        LayoutView();
    }

    private void Branch(ImmutableArray<EffectDesignNode> items, Guid? owner, bool alternative, double left)
    {
        width = Math.Max(width, left + WIDTH);
        for (var i = 0; i < items.Length; i++)
        {
            var node = items[i];
            var row = rows.Count;
            var box = LayoutFields(node, left, height);
            width = Math.Max(width, box.Right);
            height += box.Height + 4;
            rows.Add(default);
            if (node.IsContainer() && !work.Collapsed.Contains(node.Id))
            {
                Contents(node, left + INDENT);
                height += 10;
            }
            rows[row] = (node, box, new(owner, alternative, i), height, "");
        }
        if (items is not [{ Kind: "elif" }])
        {
            rows.Add((null, new(left, height, WIDTH, 26), new(owner, alternative, items.Length), 0,
                "+  " + Localization.Get("EffectDesigner.Insert")));
            height += 31;
        }
    }

    private void Contents(EffectDesignNode node, double left)
    {
        Branch(node.Children, node.Id, false, left);
        if (node.Kind is "if" or "elif")
        {
            rows.Add((null, new(left, height, WIDTH, 26), new(node.Id, true, 0), 0, BlockPalette.Label("else")));
            height += 30;
            Branch(node.Alternative, node.Id, true, left);
        }
    }

    internal void Center()
    {
        fit = true;
        LayoutView();
    }

    internal void Reveal(Guid? id)
    {
        var box = rows.FirstOrDefault(r => r.Node?.Id == id).Box;
        if (id.HasValue && !new Rect(Bounds.Size).Contains(box.TransformToAABB(transform)))
        {
            fit = false;
            pan = new Point(Bounds.Width / 2, Bounds.Height / 2) - box.Center * zoom;
            LayoutView();
        }
    }

    internal void Zoom(double ratio, Point? origin = null)
    {
        fit = false;
        var center = origin ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        var world = transform.Invert().Transform(center);
        zoom = Math.Clamp(zoom * ratio, 0.4, 2.5);
        pan = center - world * zoom;
        LayoutView();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.WidthChanged && rows.Count > 0)
        {
            LayoutRows();
            return;
        }
        LayoutView();
    }

    private void LayoutView()
    {
        if (fit && width > 0)
        {
            zoom = Math.Clamp(Math.Min((Bounds.Width - 36) / width, (Bounds.Height - 42) / height), .72, 1.05);
            pan = new(Math.Max(12, (Bounds.Width - width * zoom) / 2), Math.Max(16, (Bounds.Height - height * zoom) / 2));
        }
        transform = Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(pan.X, pan.Y);
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    internal EffectCanvasPreferences Appearance { get; private set; } = new();

    internal void ApplyAppearance(EffectCanvasPreferences settings)
    {
        Appearance = settings;
        InvalidateVisual();
    }

    private IBrush Resource(string name, IBrush fallback) =>
        this.TryFindResource(name, ActualThemeVariant, out var resource) && resource is IBrush brush ? brush : fallback;

    private IBrush DrawGrid(DrawingContext context, Rect bounds)
    {
        var color = Color.Parse(Appearance.BackgroundColor);
        context.FillRectangle(new SolidColorBrush(color), bounds);
        if (Appearance.ShowGrid)
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var grid = new Pen(new SolidColorBrush(Color.Parse(Appearance.GridColor)), 1 / scale);
            var step = Appearance.GridSpacing * zoom;
            double Align(double position) => (Math.Floor(position * scale) + 0.5) / scale;
            for (var x = pan.X % step; x < bounds.Width; x += step)
            {
                context.DrawLine(grid, new(Align(x), 0), new(Align(x), bounds.Height));
            }
            for (var y = pan.Y % step; y < bounds.Height; y += step)
            {
                context.DrawLine(grid, new(0, Align(y)), new(bounds.Width, Align(y)));
            }
        }
        return 0.299 * color.R + 0.587 * color.G + 0.114 * color.B < 150 ? Brushes.White : Brushes.Black;
    }

    internal static Color Hue(string kind) => Color.Parse(kind switch
    {
        "if" or "elif" or "for" => "#AD591C",
        "scope" or "unit" or "state" or "order" => "#18736D",
        "segment" or "stagger" or "delay" => "#6051AB",
        "group" or "rise" or "bounce" or "scale" or "fade" or "move" or "rotate" => "#9F416F",
        "at" => "#3062AC",
        _ => "#48608A"
    });

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        using var clip = context.PushClip(bounds);
        var foreground = DrawGrid(context, bounds);
        var border = Resource("PreviewBorder", Brushes.SlateGray);
        using var projection = context.PushTransform(transform);
        var visible = bounds.TransformToAABB(transform.Invert());
        foreach (var (node, box, _, bottom, label) in rows)
        {
            if (box.Top > visible.Bottom)
            {
                break;
            }
            if (node == null)
            {
                if (box.Intersects(visible))
                {
                    using var muted = context.PushOpacity(.58);
                    context.DrawRectangle(null, new Pen(border, 1, DashStyle.Dash), box, 5, 5);
                    Caption(context, label, box.Deflate(new Thickness(12, 0)), foreground, 12);
                }
                continue;
            }
            if (bottom < visible.Top)
            {
                continue;
            }
            var brush = new SolidColorBrush(node.Kind == "group" && Color.TryParse(node.Color, out var color)
                ? color : Hue(node.Kind));
            if (bottom > box.Bottom + 5)
            {
                context.DrawRectangle(brush, null, new(box.X, box.Center.Y, 10, bottom - box.Center.Y - 3), 4, 4);
                context.DrawRectangle(brush, null, new(box.X, bottom - 11, box.Width, 8), 4, 4);
            }
            if (!visible.Intersects(box))
            {
                continue;
            }
            if (work.SelectedId == node.Id || problem == node.Id)
            {
                context.DrawRectangle(null, new Pen(problem == node.Id ? Brushes.OrangeRed : foreground, 2), box.Inflate(2), 8, 8);
            }
            context.DrawRectangle(brush, null, box, 7, 7);
            context.DrawRectangle(brush, null, new(box.X + 19, box.Bottom - 3, 21, 8), 3, 3);
            var glyph = node.IsContainer() ? work.Collapsed.Contains(node.Id) ? "▸" : "▾" : "⠿";
            Caption(context, glyph, new(box.X + 9, box.Y, 19, box.Height), Brushes.White, 15);
            var title = node.Kind == "group" ? node.Text : BlockPalette.Label(node.Kind);
            Caption(context, title, new(box.X + 30, box.Y, FIELD_LEFT - 34, box.Height), Brushes.White, 13);
            DrawFields(context, node, box);
        }
        if (insertion is { } marker)
        {
            context.DrawRectangle(foreground, null, new(marker.Anchor.X, marker.Anchor.Y - 3, WIDTH, 5), 2, 2);
        }
    }

    private void Caption(DrawingContext context, string text, Rect box, IBrush color, double size)
    {
        using var layout = WorkbenchTextFormatting.CreateLayout(this, text, size, color, maximumWidth: box.Width);
        layout.Draw(context, WorkbenchTextFormatting.CenteredOrigin(layout, box));
    }

    internal void PreviewDrop(Point point, EffectDesignNode item)
    {
        insertion = null;
        HoverField(null);
        var world = transform.Invert().Transform(point);
        if (new Rect(Bounds.Size).Contains(point))
        {
            var hit = rows.Find(r => r.Box.Inflate(3).Contains(world));
            if (hit.Box.Width > 0)
            {
                var slot = hit.Slot;
                var anchor = hit.Box.TopLeft;
                if (hit.Node != null && world.Y > hit.Box.Center.Y)
                {
                    if (hit.Node.IsContainer() && world.X > hit.Box.X + INDENT &&
                        work.Nodes.Fits(new(hit.Node.Id, false, 0), item))
                    {
                        slot = new(hit.Node.Id, false, 0);
                        anchor = new(hit.Box.X + INDENT, hit.Box.Bottom);
                    }
                    else
                    {
                        slot = slot with { Index = slot.Index + 1 };
                        anchor = new(hit.Box.X, hit.Bottom);
                    }
                }
                if (work.Nodes.Fits(slot, item))
                {
                    insertion = (slot, anchor);
                }
            }
        }
        InvalidateVisual();
    }

    internal void CompleteDrop(Point point, EffectDesignNode item)
    {
        PreviewDrop(point, item);
        var target = insertion;
        insertion = null;
        if (target.HasValue)
        {
            DropBlock?.Invoke(item, target.Value.Slot);
        }
        InvalidateVisual();
    }

    internal void Cancel()
    {
        insertion = null;
        moving = null;
        var captured = pointer;
        pointer = null;
        captured?.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        previous = start = e.GetPosition(this);
        var world = transform.Invert().Transform(start);
        var hit = rows.Find(r => r.Box.Contains(world));
        if (hit.Node is { } node)
        {
            Pick?.Invoke(node.Id);
            if (node.IsContainer() && (world.X < hit.Box.Left + 29 || e.ClickCount >= 2 && FieldAt(start) == null))
            {
                if (e.ClickCount >= 2)
                {
                    Enter?.Invoke(node.Id);
                }
                else
                {
                    Toggle?.Invoke(node.Id);
                }
                return;
            }
        }
        else if (hit.Box.Width > 0)
        {
            AddHere?.Invoke(hit.Slot);
            return;
        }
        moving = hit.Node;
        dragged = false;
        pointer = e.Pointer;
        pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer != pointer)
        {
            HoverField(e.GetPosition(this));
            return;
        }
        var point = e.GetPosition(this);
        if (!dragged && ((Vector)(point - start)).Length < 5)
        {
            return;
        }
        dragged = true;
        if (moving == null)
        {
            fit = false;
            pan += point - previous;
            LayoutView();
        }
        else
        {
            PreviewDrop(point, moving);
        }
        previous = point;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer == pointer)
        {
            if (dragged && moving is { } node)
            {
                CompleteDrop(e.GetPosition(this), node);
            }
            var field = dragged ? null : FieldAt(start);
            Cancel();
            if (field is { } hit)
            {
                OpenField(hit.Id, hit.Field.Key);
            }
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        pointer = null;
        moving = null;
        insertion = null;
        InvalidateVisual();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            Zoom(Math.Pow(1.12, e.Delta.Y), e.GetPosition(this));
        }
        else
        {
            fit = false;
            pan += new Vector(e.Delta.X * 38, e.Delta.Y * 38);
            LayoutView();
        }
        e.Handled = true;
    }
}
