using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace HospitalUsers.UI;

/// <summary>
/// Monochrome thin-stroke clinical icon set rendered purely with GDI+.
/// </summary>
public enum HospitalIconKind
{
    User,
    Lock,
    Eye,
    EyeOff,
    Mail,
    Phone,
    ShieldCheck,
    HospitalCross,
    Search,
    Refresh,
    LogOut,
    Dashboard,
    Users,
    FileLog,
    AlertTriangle,
    ArrowLeft,
    Check,
    Key
}

/// <summary>
/// Lightweight vector icon renderer using GDI+ on a 24x24 virtual grid (stroke 1.6f).
/// Produces crisp DPI-aware bitmaps or draws directly onto a <see cref="Graphics"/> surface.
/// </summary>
public static class HospitalIcons
{
    private const float VirtualSize = 24f;
    private const float DefaultStrokeWidth = 1.6f;

    private static readonly ConcurrentDictionary<(HospitalIconKind Kind, int Argb, int LogicalSize, int Dpi), Bitmap> Cache = new();

    /// <summary>
    /// Renders a new DPI-scaled bitmap for the requested icon. Caller owns disposal.
    /// </summary>
    public static Bitmap CreateBitmap(HospitalIconKind kind, Color color, int logicalSize = 18, int dpi = 96)
    {
        int safeDpi = dpi > 0 ? dpi : 96;
        int safeLogical = Math.Clamp(logicalSize, 8, 128);
        int pixelSize = Math.Max(12, (int)Math.Round(safeLogical * (safeDpi / 96f)));

        var bitmap = new Bitmap(pixelSize, pixelSize, PixelFormat.Format32bppArgb);
        bitmap.SetResolution(safeDpi, safeDpi);

        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        Draw(g, kind, new RectangleF(0f, 0f, pixelSize, pixelSize), color, DefaultStrokeWidth);
        return bitmap;
    }

    /// <summary>
    /// Returns a cached DPI-scaled bitmap for the requested icon. Do not dispose the returned instance.
    /// </summary>
    public static Bitmap GetCached(HospitalIconKind kind, Color color, int logicalSize = 18, int dpi = 96)
    {
        int safeDpi = dpi > 0 ? dpi : 96;
        int safeLogical = Math.Clamp(logicalSize, 8, 128);
        var key = (kind, color.ToArgb(), safeLogical, safeDpi);
        return Cache.GetOrAdd(key, static k => CreateBitmap(k.Kind, Color.FromArgb(k.Argb), k.LogicalSize, k.Dpi));
    }

    /// <summary>
    /// Draws a crisp monochrome vector icon inside <paramref name="bounds"/> directly on <paramref name="g"/>.
    /// </summary>
    public static void Draw(Graphics g, HospitalIconKind kind, RectangleF bounds, Color color, float strokeWidth = DefaultStrokeWidth)
    {
        ArgumentNullException.ThrowIfNull(g);

        if (bounds.Width <= 1f || bounds.Height <= 1f)
        {
            return;
        }

        float size = Math.Min(bounds.Width, bounds.Height);
        float offsetX = bounds.X + (bounds.Width - size) / 2f;
        float offsetY = bounds.Y + (bounds.Height - size) / 2f;
        float scale = size / VirtualSize;

        GraphicsState state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TranslateTransform(offsetX, offsetY);
            g.ScaleTransform(scale, scale);

            using var pen = new Pen(color, strokeWidth)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            using var brush = new SolidBrush(color);

            DrawGeometry(g, kind, pen, brush);
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static void DrawGeometry(Graphics g, HospitalIconKind kind, Pen pen, SolidBrush brush)
    {
        switch (kind)
        {
            case HospitalIconKind.User:
                g.DrawEllipse(pen, 8.2f, 4f, 7.6f, 7.6f);
                g.DrawArc(pen, 4.5f, 13.8f, 15f, 12.2f, 192f, 156f);
                break;

            case HospitalIconKind.Lock:
                using (var body = UiTheme.CreateRoundedRectPath(new RectangleF(5f, 10.5f, 14f, 9.5f), 2.2f))
                {
                    g.DrawPath(pen, body);
                }
                g.DrawArc(pen, 8f, 4f, 8f, 11f, 180f, 180f);
                g.DrawLine(pen, 8f, 9.5f, 8f, 10.5f);
                g.DrawLine(pen, 16f, 9.5f, 16f, 10.5f);
                g.FillEllipse(brush, 10.9f, 14f, 2.2f, 2.2f);
                g.DrawLine(pen, 12f, 15.6f, 12f, 17.4f);
                break;

            case HospitalIconKind.Eye:
                using (var eyePath = new GraphicsPath())
                {
                    eyePath.AddBezier(2.8f, 12f, 6.2f, 6.2f, 17.8f, 6.2f, 21.2f, 12f);
                    eyePath.AddBezier(21.2f, 12f, 17.8f, 17.8f, 6.2f, 17.8f, 2.8f, 12f);
                    g.DrawPath(pen, eyePath);
                }
                g.DrawEllipse(pen, 9.1f, 9.1f, 5.8f, 5.8f);
                break;

            case HospitalIconKind.EyeOff:
                using (var eyeOffPath = new GraphicsPath())
                {
                    eyeOffPath.AddBezier(2.8f, 12f, 6.2f, 6.2f, 17.8f, 6.2f, 21.2f, 12f);
                    eyeOffPath.AddBezier(21.2f, 12f, 17.8f, 17.8f, 6.2f, 17.8f, 2.8f, 12f);
                    g.DrawPath(pen, eyeOffPath);
                }
                g.DrawEllipse(pen, 9.1f, 9.1f, 5.8f, 5.8f);
                g.DrawLine(pen, 4f, 4f, 20f, 20f);
                break;

            case HospitalIconKind.Mail:
                using (var mailRect = UiTheme.CreateRoundedRectPath(new RectangleF(3f, 5.5f, 18f, 13f), 2f))
                {
                    g.DrawPath(pen, mailRect);
                }
                g.DrawLines(pen, [new PointF(3.6f, 7f), new PointF(12f, 13f), new PointF(20.4f, 7f)]);
                break;

            case HospitalIconKind.Phone:
                using (var phonePath = new GraphicsPath())
                {
                    phonePath.AddLines(
                    [
                        new PointF(6.2f, 4.2f),
                        new PointF(9.1f, 4.2f),
                        new PointF(10.5f, 8.2f),
                        new PointF(8.3f, 9.8f)
                    ]);
                    phonePath.AddBezier(8.3f, 9.8f, 9.8f, 12.6f, 11.4f, 14.2f, 14.2f, 15.7f);
                    phonePath.AddLines(
                    [
                        new PointF(15.8f, 13.5f),
                        new PointF(19.8f, 14.9f),
                        new PointF(19.8f, 17.8f)
                    ]);
                    phonePath.AddBezier(19.8f, 17.8f, 19.8f, 19.4f, 18.2f, 20.2f, 16.5f, 19.9f);
                    phonePath.AddBezier(16.5f, 19.9f, 10.6f, 19f, 5f, 13.4f, 4.1f, 7.5f);
                    phonePath.AddBezier(4.1f, 7.5f, 3.8f, 5.8f, 4.6f, 4.2f, 6.2f, 4.2f);
                    g.DrawPath(pen, phonePath);
                }
                break;

            case HospitalIconKind.ShieldCheck:
                using (var shield = new GraphicsPath())
                {
                    shield.AddLines(
                    [
                        new PointF(12f, 3f),
                        new PointF(19f, 6f),
                        new PointF(19f, 11.5f)
                    ]);
                    shield.AddBezier(19f, 11.5f, 19f, 16.2f, 15.8f, 19.4f, 12f, 21f);
                    shield.AddBezier(12f, 21f, 8.2f, 19.4f, 5f, 16.2f, 5f, 11.5f);
                    shield.AddLine(5f, 11.5f, 5f, 6f);
                    shield.CloseFigure();
                    g.DrawPath(pen, shield);
                }
                g.DrawLines(pen, [new PointF(8.8f, 12.1f), new PointF(11.1f, 14.4f), new PointF(15.5f, 9.8f)]);
                break;

            case HospitalIconKind.HospitalCross:
                using (var crossOutline = UiTheme.CreateRoundedRectPath(new RectangleF(3.5f, 3.5f, 17f, 17f), 3.6f))
                {
                    g.DrawPath(pen, crossOutline);
                }
                g.DrawLine(pen, 12f, 7.8f, 12f, 16.2f);
                g.DrawLine(pen, 7.8f, 12f, 16.2f, 12f);
                break;

            case HospitalIconKind.Search:
                g.DrawEllipse(pen, 4.5f, 4.5f, 11.5f, 11.5f);
                g.DrawLine(pen, 14.5f, 14.5f, 19.5f, 19.5f);
                break;

            case HospitalIconKind.Refresh:
                g.DrawArc(pen, 4.5f, 4.5f, 15f, 15f, 35f, 290f);
                g.DrawLines(pen, [new PointF(15.8f, 4.5f), new PointF(19.6f, 5.2f), new PointF(18.9f, 9f)]);
                break;

            case HospitalIconKind.LogOut:
                g.DrawLines(pen,
                [
                    new PointF(10f, 4.5f),
                    new PointF(5.5f, 4.5f),
                    new PointF(5.5f, 19.5f),
                    new PointF(10f, 19.5f)
                ]);
                g.DrawLine(pen, 10f, 12f, 19.2f, 12f);
                g.DrawLines(pen, [new PointF(15.8f, 8.5f), new PointF(19.3f, 12f), new PointF(15.8f, 15.5f)]);
                break;

            case HospitalIconKind.Dashboard:
                using (var tl = UiTheme.CreateRoundedRectPath(new RectangleF(4f, 4f, 6.8f, 7.5f), 1.4f))
                using (var tr = UiTheme.CreateRoundedRectPath(new RectangleF(13.2f, 4f, 6.8f, 4.8f), 1.4f))
                using (var bl = UiTheme.CreateRoundedRectPath(new RectangleF(4f, 13.8f, 6.8f, 6.2f), 1.4f))
                using (var br = UiTheme.CreateRoundedRectPath(new RectangleF(13.2f, 11.2f, 6.8f, 8.8f), 1.4f))
                {
                    g.DrawPath(pen, tl);
                    g.DrawPath(pen, tr);
                    g.DrawPath(pen, bl);
                    g.DrawPath(pen, br);
                }
                break;

            case HospitalIconKind.Users:
                g.DrawEllipse(pen, 6.2f, 4.8f, 6.2f, 6.2f);
                g.DrawArc(pen, 3f, 13.2f, 12.6f, 10.6f, 194f, 152f);
                g.DrawArc(pen, 13.6f, 5.4f, 5.2f, 5.4f, -80f, 165f);
                g.DrawArc(pen, 12.8f, 13.6f, 8.2f, 9.2f, 238f, 100f);
                break;

            case HospitalIconKind.FileLog:
                using (var doc = new GraphicsPath())
                {
                    doc.AddLines(
                    [
                        new PointF(6f, 3.5f),
                        new PointF(14.5f, 3.5f),
                        new PointF(18.5f, 7.5f),
                        new PointF(18.5f, 20.5f),
                        new PointF(6f, 20.5f)
                    ]);
                    doc.CloseFigure();
                    g.DrawPath(pen, doc);
                }
                g.DrawLines(pen, [new PointF(14.2f, 3.6f), new PointF(14.2f, 7.8f), new PointF(18.4f, 7.8f)]);
                g.DrawLine(pen, 8.8f, 11.6f, 15.6f, 11.6f);
                g.DrawLine(pen, 8.8f, 14.7f, 15.6f, 14.7f);
                g.DrawLine(pen, 8.8f, 17.7f, 13f, 17.7f);
                break;

            case HospitalIconKind.AlertTriangle:
                using (var tri = new GraphicsPath())
                {
                    tri.AddLines(
                    [
                        new PointF(12f, 4f),
                        new PointF(20.2f, 19.2f),
                        new PointF(3.8f, 19.2f)
                    ]);
                    tri.CloseFigure();
                    g.DrawPath(pen, tri);
                }
                g.DrawLine(pen, 12f, 9.5f, 12f, 14f);
                g.FillEllipse(brush, 11.05f, 15.9f, 1.9f, 1.9f);
                break;

            case HospitalIconKind.ArrowLeft:
                g.DrawLine(pen, 19.5f, 12f, 5f, 12f);
                g.DrawLines(pen, [new PointF(10.8f, 6.2f), new PointF(4.8f, 12f), new PointF(10.8f, 17.8f)]);
                break;

            case HospitalIconKind.Check:
                g.DrawLines(pen, [new PointF(4.8f, 12.6f), new PointF(9.8f, 17.6f), new PointF(19.4f, 7.2f)]);
                break;

            case HospitalIconKind.Key:
                g.DrawEllipse(pen, 4f, 8.4f, 7.4f, 7.4f);
                g.FillEllipse(brush, 6.8f, 11.2f, 1.8f, 1.8f);
                g.DrawLine(pen, 11.4f, 12.1f, 20f, 12.1f);
                g.DrawLine(pen, 16.4f, 12.1f, 16.4f, 15.3f);
                g.DrawLine(pen, 19.2f, 12.1f, 19.2f, 14.8f);
                break;
        }
    }
}
