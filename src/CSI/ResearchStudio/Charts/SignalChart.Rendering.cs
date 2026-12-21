using System.Drawing.Drawing2D;
using Csi.Research.Charts;

namespace Csi.Research.Studio.Charts;

public sealed partial class SignalChart
{
    private static readonly string[] Lanes = ["Amplitude", "Phase", "RSSI", "Spread"];
    private readonly PointF[] points = new PointF[SignalHistory.Capacity];

    private string Status() => state switch
    {
        StudioState.Starting => T("Starting"),
        StudioState.Disconnected => T("Disconnected"),
        StudioState.Stopping or StudioState.Stopped => T("Stopped"),
        StudioState.Unavailable => T("Unavailable"),
        StudioState.Failed or StudioState.CleanupIncomplete => T("Failed"),
        _ when window.Paused => T("Paused"),
        _ when invalid => T("Invalid"),
        _ when window.Display.Count == 0 => T("Missing"),
        _ => T(window.Following ? "Follow" : "History")
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        plot = Rectangle.Empty;
        Graphics g = e.Graphics;
        int line = Font.Height + 4, pad = line / 2;
        int verticalPad = ClientSize.Height - toolbar.Bottom < 15 * line ? 2 : pad;
        int width = ClientSize.Width - 2 * pad, top = toolbar.Bottom + verticalPad;
        int bottom = ClientSize.Height - line - verticalPad;
        if (width <= 0 || bottom <= top) return;

        // Use one graphics pipeline throughout the paint. Repeated GDI device-context
        // transitions for labels can copy the entire backing bitmap on each call.
        using var ink = new SolidBrush(ForeColor);
        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter
        };
        int Measure(string label) => (int)Math.Ceiling(g.MeasureString(label, Font).Width);
        void Label(string text, int x, int y, int w, StringAlignment align = StringAlignment.Near)
        {
            format.Alignment = align;
            g.DrawString(text, Font, ink, new RectangleF(x, y, w, line), format);
        }

        var history = window.Display;
        long start = window.StartUs, end = window.EndUs;
        int first = Math.Max(0, history.LowerBound(start) - 1);
        int limit = end == long.MaxValue ? history.Count : Math.Min(history.Count, history.LowerBound(end + 1) + 1);
        int gaps = 0;
        for (int i = first; i < limit; i++)
            if (history[i].GapBefore && history[i].ElapsedUs >= start && history[i].ElapsedUs <= end)
                gaps++;
        string forward = history.From == null ? T("Forward") : $"{history.From} → {history.To}";
        string reverse = history.From == null ? T("Reverse") : $"{history.To} → {history.From}";
        string status = $"{Status()}  ·  {(window.WidthUs / 1e6).ToString("0.###", Culture)} s";
        if (gaps > 0) status += $"  ·  {T("Gaps")} {gaps.ToString(Culture)}";
        int statusWidth = Measure(status) + pad;
        int axis = Measure("−9.999E+308") + pad;
        int legendWidth = width - statusWidth;
        bool wrap = legendWidth < 3 * (line + pad + Measure(T("Threshold")));
        int laneHeight = (bottom - top - (wrap ? 2 : 1) * line - verticalPad) / 4;
        if (laneHeight < 2 * line + Math.Max(8, line / 2) || width < axis + Measure("0000.000") * 2 + Measure(T("Elapsed")) + pad)
        {
            Label(T("Resize"), pad, top, width);
            return;
        }

        using var surface = new SolidBrush(Surface);
        using var grid = new Pen(Dark ? Color.FromArgb(50, 70, 96) : Color.FromArgb(214, 229, 247));
        float stroke = Math.Max(1, DeviceDpi / 96f);
        using var primary = new Pen(Primary, stroke);
        using var secondary = new Pen(Secondary, stroke) { DashStyle = DashStyle.Dash };
        using var threshold = new Pen(ForeColor, stroke) { DashStyle = DashStyle.Dot };
        using var forwardGap = new SolidBrush(Primary);
        using var reverseGap = new SolidBrush(Secondary);

        Label(status, pad, top, width, StringAlignment.Far);
        if (wrap)
        {
            top += line;
            legendWidth = width;
        }
        void Key(int index, Pen pen, string text)
        {
            int cell = legendWidth / 3, x = pad + index * cell;
            g.DrawLine(pen, x, top + pad, x + line, top + pad);
            Label(text, x + line + pad, top, cell - line - pad);
        }
        Key(0, primary, forward);
        Key(1, secondary, reverse);
        Key(2, threshold, T("Threshold"));
        top += line + verticalPad;

        plot = new Rectangle(pad + axis, top, width - axis, laneHeight * 4);
        string Time(long us) => (us / 1_000_000m).ToString("0.###", Culture);
        string left = Time(start), right = Time(end);
        int leftWidth = Measure(left), rightWidth = Measure(right);
        Label(left, plot.Left, plot.Bottom, Math.Min(leftWidth, plot.Width / 2));
        Label(right, plot.Right - Math.Min(rightWidth, plot.Width / 2), plot.Bottom,
            Math.Min(rightWidth, plot.Width / 2), StringAlignment.Far);
        if (leftWidth + rightWidth + Measure(T("Elapsed")) + pad <= plot.Width)
            Label(T("Elapsed"), plot.Left + leftWidth, plot.Bottom, plot.Width - leftWidth - rightWidth,
                StringAlignment.Center);

        for (int lane = 0; lane < Lanes.Length; lane++)
        {
            int y = top + lane * laneHeight;
            // Reserve a fixed strip outside the value axis. A null must never acquire a
            // numeric Y coordinate or erase another trace at the same time and value.
            int gapTop = y + line;
            var area = new Rectangle(plot.Left, y + 2 * line, plot.Width, laneHeight - 2 * line);
            g.FillRectangle(surface, area);
            for (int tick = 1; tick < 4; tick++)
            {
                int x = area.Left + tick * area.Width / 4;
                g.DrawLine(grid, x, area.Top, x, area.Bottom - 1);
            }

            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            bool samples = false, hasGaps = false;
            int seriesCount = lane == 3 ? 3 : 2;
            for (int series = 0; series < seriesCount; series++)
            {
                // Match the legend order and colors. Merge overlapping marks only within
                // this series, so a dense run costs one fill and coincident gaps stay distinct.
                int gapLeft = -1, gapRight = -1;
                int markerHeight = Math.Max(2, line / 4);
                int markerY = gapTop + (2 * series + 1) * line / (2 * seriesCount) - markerHeight / 2;
                Brush brush = series == 0 ? forwardGap : series == 1 ? reverseGap : ink;
                void FlushGap()
                {
                    if (gapLeft < 0) return;
                    g.FillRectangle(brush, gapLeft, markerY, gapRight - gapLeft, markerHeight);
                    hasGaps = true;
                }
                for (int i = first; i < limit; i++)
                {
                    ref readonly var row = ref history[i];
                    double? reading = Read(row, lane, series);
                    if ((reading == null || row.GapBefore) && row.ElapsedUs >= start && row.ElapsedUs <= end)
                    {
                        int x = area.Left + (int)Math.Round((row.ElapsedUs - start) /
                            (double)window.WidthUs * (area.Width - 1));
                        int leftEdge = Math.Max(area.Left, x - markerHeight);
                        if (leftEdge > gapRight)
                        {
                            FlushGap();
                            gapLeft = leftEdge;
                        }
                        gapRight = Math.Min(area.Right, x + markerHeight + 1);
                    }
                    if (reading is not double value) continue;
                    if (row.ElapsedUs < start && (i + 1 >= limit || history[i + 1].GapBefore ||
                        Read(history[i + 1], lane, series) == null)) continue;
                    if (row.ElapsedUs > end && (i == first || row.GapBefore ||
                        Read(history[i - 1], lane, series) == null)) continue;
                    low = Math.Min(low, value);
                    high = Math.Max(high, value);
                    samples |= series != 2;
                }
                FlushGap();
            }

            string Value(double d) => d.ToString("G4", Culture);
            string title = T(Lanes[lane]);
            // In a short pane, keep both bounds in the header instead of stacking axis labels.
            bool compact = low <= high && area.Height < (low == high ? line : 2 * line);
            string bounds = !compact ? "" : low == high ? Value(low) : $"{Value(low)} – {Value(high)}";
            int boundsWidth = compact ? Measure(bounds) + pad : 0;
            Label(samples ? title : $"{title}  ·  {T("Missing")}", pad, y, width - boundsWidth);
            if (hasGaps) Label(T("Gaps"), pad, gapTop, axis - pad, StringAlignment.Far);
            if (low > high) continue;
            if (compact)
                Label(bounds, pad + width - boundsWidth, y, boundsWidth, StringAlignment.Far);
            else if (low == high)
                Label(Value(low), pad, area.Top + (area.Height - line) / 2, axis - pad, StringAlignment.Far);
            else
            {
                Label(Value(high), pad, area.Top, axis - pad, StringAlignment.Far);
                Label(Value(low), pad, area.Bottom - line, axis - pad, StringAlignment.Far);
            }

            var saved = g.Save();
            g.SetClip(area, CombineMode.Intersect);
            DrawTrace(g, primary, area, first, limit, lane, 0, low, high);
            DrawTrace(g, secondary, area, first, limit, lane, 1, low, high);
            if (lane == 3) DrawTrace(g, threshold, area, first, limit, lane, 2, low, high);
            g.Restore(saved);
        }
    }

    private static double? Read(in SignalRow row, int lane, int series)
    {
        if (series == 2) return row.Threshold;
        var sample = series == 0 ? row.Forward : row.Reverse;
        return lane switch
        {
            0 => sample.Amplitude,
            1 => sample.PhaseRad,
            2 => sample.RssiDbm,
            _ => sample.Spread
        };
    }

    private void DrawTrace(Graphics g, Pen pen, Rectangle area, int first, int limit,
        int lane, int series, double low, double high)
    {
        var history = window.Display;
        long start = window.StartUs, end = window.EndUs;
        int count = 0;
        // Keep the ends of each horizontal pixel run. Do not reduce across breaks or
        // discard short vertical excursions, even when many samples share one column.
        void Point(float x, double y)
        {
            float pixel = (float)Math.Round(y);
            if (count >= 2 && points[count - 1].Y == pixel && points[count - 2].Y == pixel)
                count--;
            if (count == 0 || points[count - 1].X != x || points[count - 1].Y != pixel)
                points[count++] = new(x, pixel);
        }
        void Flush()
        {
            if (count == 1)
            {
                var p = points[0];
                g.DrawLine(pen, p.X - 1, p.Y, p.X + 1, p.Y);
            }
            else if (count > 1) g.DrawLines(pen, points.AsSpan(0, count));
            count = 0;
        }

        // Subtract before conversion to preserve microseconds. Clip crossing segments in data
        // space so even extreme finite endpoints never reach GDI+ as unbounded coordinates.
        long previous = 0;
        double previousY = 0;
        bool connected = false;
        for (int i = first; i < limit; i++)
        {
            ref readonly var row = ref history[i];
            double? value = Read(row, lane, series);
            if (row.GapBefore || value == null)
            {
                Flush();
                connected = false;
                if (value == null) continue;
            }
            long time = row.ElapsedUs;
            double ratio = low == high ? .5 : double.IsFinite(high - low)
                ? (value.Value - low) / (high - low)
                : (value.Value / 2 - low / 2) / (high / 2 - low / 2);
            double y = area.Bottom - 3 - ratio * (area.Height - 6);
            double Edge(long edge) => previousY + (y - previousY) * ((edge - previous) / (double)(time - previous));
            if (connected && previous < start && time >= start)
                Point(area.Left, Edge(start));
            if (time >= start && time <= end)
                Point(area.Left + (float)((time - start) / (double)window.WidthUs * (area.Width - 1)), y);
            if (connected && previous <= end && time > end)
                Point(area.Right - 1, Edge(end));
            connected = true;
            previous = time;
            previousY = y;
        }
        Flush();
    }
}
