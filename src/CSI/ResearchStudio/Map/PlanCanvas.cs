using System.Drawing.Drawing2D;

namespace Csi.Research.Studio;

internal sealed class PlanCanvas : Control
{
    private PlanLevel level = new(1, false);
    private StudioPalette colors = StudioPalette.Dark;
    private float zoom = 1;
    private PointF pan;
    private Point origin;
    private PointF start;
    private PlanItem? drag;
    private bool panning;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal PlanLevel Level
    {
        get => level;
        set { EndGesture(); level = value; Fit(); }
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Snap { get; set; } = true;
    public event Action? Edited;

    public PlanCanvas()
    {
        DoubleBuffered = true;
        TabStop = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.Graphic;
    }

    public void Apply(StudioPalette palette)
    {
        colors = palette;
        BackColor = colors.Surface;
        Invalidate();
    }

    private int Radius => Math.Max(9, Font.Height * 2 / 3);
    private float ScaleFactor => zoom * Math.Max(.001f, Math.Min(
        (Width - 2f * Radius - 12) / Level.Width, (Height - 2f * Radius - 12) / Level.Depth));

    private PointF Pixel(float x, float y) => new(
        Width / 2f + pan.X + (x - Level.Width / 2f) * ScaleFactor,
        Height / 2f + pan.Y + (y - Level.Depth / 2f) * ScaleFactor);

    private PointF Center(PlanItem item) => Pixel(item.X + item.Width / 2f, item.Y + item.Depth / 2f);

    public void Fit()
    {
        zoom = 1;
        pan = PointF.Empty;
        Invalidate();
    }

    public void Zoom(float factor, Point? anchor = null)
    {
        Point focus = anchor ?? new Point(Width / 2, Height / 2);
        float next = Math.Clamp(zoom * factor, .5f, 64);
        pan.X += (focus.X - Width / 2f - pan.X) * (1 - next / zoom);
        pan.Y += (focus.Y - Height / 2f - pan.Y) * (1 - next / zoom);
        zoom = next;
        Invalidate();
    }

    public void Reveal()
    {
        if (Level.Selected is { } item)
        {
            var p = Center(item);
            if (!Rectangle.Inflate(ClientRectangle, -Radius, -Radius).Contains(Point.Round(p)))
            {
                pan.X += Width / 2f - p.X;
                pan.Y += Height / 2f - p.Y;
            }
        }
        Invalidate();
    }

    public void EndGesture()
    {
        panning = false;
        drag = null;
        if (IsHandleCreated && Capture) Capture = false;
    }

    private IEnumerable<PlanItem> DrawingOrder() => Level.Items
        .OrderBy(item => item.Kind != PlanKind.Obstacle)
        .ThenBy(item => item == Level.Selected);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button is not (MouseButtons.Left or MouseButtons.Middle)) return;
        Focus();
        origin = e.Location;
        drag = e.Button == MouseButtons.Left ? DrawingOrder().LastOrDefault(item =>
        {
            var center = Center(item);
            return Math.Abs(center.X - e.X) <= Math.Max(Radius, item.Width * ScaleFactor / 2) &&
                   Math.Abs(center.Y - e.Y) <= Math.Max(Radius, item.Depth * ScaleFactor / 2);
        }) : null;
        panning = drag == null;
        start = drag == null ? pan : new PointF(drag.X, drag.Y);
        Capture = true;
        if (drag != null)
        {
            Level.Selected = drag;
            Edited?.Invoke();
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int dx = e.X - origin.X, dy = e.Y - origin.Y;
        if (panning)
        {
            pan = new(start.X + dx, start.Y + dy);
            Invalidate();
        }
        else if (drag != null)
        {
            Level.Move(drag, (int)Math.Round(start.X + dx / ScaleFactor),
                (int)Math.Round(start.Y + dy / ScaleFactor), Snap);
            Edited?.Invoke();
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        EndGesture();
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndGesture();
    }

    protected override void OnMouseWheel(MouseEventArgs e) => Zoom(e.Delta > 0 ? 1.25f : .8f, e.Location);

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is
        Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int dx = 0, dy = 0;
        switch (e.KeyCode)
        {
            case Keys.Home: Fit(); break;
            case Keys.Oemplus: case Keys.Add: Zoom(1.25f); break;
            case Keys.OemMinus: case Keys.Subtract: Zoom(.8f); break;
            case Keys.Space:
                if (Level.Items.Count != 0)
                {
                    int index = Level.Selected == null ? -1 : Level.Items.IndexOf(Level.Selected);
                    Level.Selected = Level.Items[(index + 1) % Level.Items.Count];
                    Edited?.Invoke();
                    Reveal();
                }
                break;
            case Keys.Left: dx = -1; break;
            case Keys.Right: dx = 1; break;
            case Keys.Up: dy = -1; break;
            case Keys.Down: dy = 1; break;
            default: return;
        }
        if (dx != 0 || dy != 0)
        {
            if (e.Shift || Level.Selected == null)
            {
                pan.X += dx * 24;
                pan.Y += dy * 24;
                Invalidate();
            }
            else
            {
                var item = Level.Selected;
                int step = Snap ? PlanLevel.Grid : 1;
                Level.Move(item, item.X + dx * step, item.Y + dy * step, Snap);
                Edited?.Invoke();
                Reveal();
            }
        }
        e.SuppressKeyPress = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var corner = Pixel(0, 0);
        float w = Level.Width * ScaleFactor, h = Level.Depth * ScaleFactor;
        using var grid = new Pen(colors.Separator);
        using var border = new Pen(colors.TextMuted, 2);
        using var fill = new SolidBrush(colors.SurfaceAlt);
        using var focus = new Pen(colors.Accent);
        using var arrow = new Pen(colors.Link, 2) { DashStyle = DashStyle.Dash };
        using var head = new SolidBrush(colors.Link);
        float step = PlanLevel.Grid * ScaleFactor;
        while (step < 10) step *= 5;
        for (float x = step; x < w; x += step)
            g.DrawLine(grid, corner.X + x, corner.Y, corner.X + x, corner.Y + h);
        for (float y = step; y < h; y += step)
            g.DrawLine(grid, corner.X, corner.Y + y, corner.X + w, corner.Y + y);
        g.DrawRectangle(border, corner.X, corner.Y, w, h);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var item in DrawingOrder())
        {
            var c = Center(item);
            float r = Radius;
            using var outline = new Pen(item == Level.Selected ? colors.Accent : colors.Text, item == Level.Selected ? 3 : 1);
            if (item.Kind == PlanKind.Obstacle)
            {
                var p = Pixel(item.X, item.Y);
                float iw = item.Width * ScaleFactor, ih = item.Depth * ScaleFactor;
                g.FillRectangle(fill, p.X, p.Y, iw, ih);
                g.DrawRectangle(outline, p.X, p.Y, iw, ih);
            }
            else if (item.Kind == PlanKind.Device)
            {
                g.FillEllipse(fill, c.X - r, c.Y - r, 2*r, 2*r);
                g.DrawEllipse(outline, c.X - r, c.Y - r, 2*r, 2*r);
            }
            else
            {
                g.FillRectangle(fill, c.X - r, c.Y - r, 2*r, 2*r);
                g.DrawRectangle(outline, c.X - r, c.Y - r, 2*r, 2*r);
            }
            TextRenderer.DrawText(g, item.Id.ToString(), Font,
                new Rectangle((int)c.X - Radius * 2, (int)c.Y - Radius, Radius * 4, Radius * 2),
                item == Level.Selected ? colors.Accent : colors.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        foreach (var (from, to) in Level.Links)
        {
            var a = Center(from);
            var b = Center(to);
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float length = MathF.Sqrt(dx*dx + dy*dy);
            if (length < Radius * 2 + 8) continue; // Direction remains available in the editor.
            var state = g.Save();
            g.TranslateTransform(a.X, a.Y);
            g.RotateTransform(MathF.Atan2(dy, dx) * 180 / MathF.PI);
            g.DrawLine(arrow, Radius, -4, length - Radius, -4);
            float tip = length / 2 + 4;
            g.FillPolygon(head, new PointF[] { new(tip, -4), new(tip - 8, -8), new(tip - 8, 0) });
            g.Restore(state);
        }
        if (Focused) g.DrawRectangle(focus, 1, 1, Width - 3, Height - 3);
    }
}
