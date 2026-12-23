using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Csi.Research.Studio;

/// <summary>
/// Live preview renderer. Holds at most one rendered image for the latest frame
/// plus a rule-of-thirds framing guide overlay. No frame history is kept: each
/// <see cref="SetFrame"/> replaces the single image and <see cref="ClearImage"/>
/// releases it, so nothing survives cancellation, failure, close or deactivation.
/// </summary>
internal sealed class PreviewBox : Control, IStudioThemed
{
    private const int GuideDivisions = 3;
    private Bitmap? image;
    private readonly byte[] row = new byte[PreviewSession.Width * 3];
    private StudioPalette palette = StudioPalette.Dark;
    private string caption = string.Empty;

    public PreviewBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        // Smallest usable 16:9 viewport; grows with the page width.
        MinimumSize = new Size(160, 90);
        Size = new Size(640, 360);
        TabStop = false;
    }

    /// <summary>Framing guide overlay (rule of thirds) over the image area.</summary>
    [System.ComponentModel.DefaultValue(false)]
    internal bool ShowGuide { get; set; }

    internal bool HasImage => image is not null;

    internal void SetCaption(string value)
    {
        caption = value;
        Invalidate();
    }

    /// <summary>Replace the single rendered image from a packed RGB24 frame.
    /// The pipe carries R,G,B byte order; GDI+ 24-bit bitmaps are B,G,R, so each
    /// pixel is channel-swapped here instead of being stored twice.</summary>
    internal void SetFrame(byte[] rgb24, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(rgb24);
        if (width <= 0 || height <= 0 || rgb24.Length < checked(width * height * 3))
            throw new ArgumentOutOfRangeException(nameof(rgb24));
        if (image is null || image.Width != width || image.Height != height)
        {
            image?.Dispose();
            image = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        }
        var bounds = new Rectangle(0, 0, width, height);
        var data = image.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            // Swap a row at a time. Keep the caller's RGB buffer unchanged.

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x += PreviewSession.Width)
                {
                    int bytes = Math.Min(width - x, PreviewSession.Width) * 3;
                    int source = (y * width + x) * 3;
                    for (int j = 0; j < bytes; j += 3)
                    {
                        row[j] = rgb24[source + j + 2];
                        row[j + 1] = rgb24[source + j + 1];
                        row[j + 2] = rgb24[source + j];
                    }
                    Marshal.Copy(row, 0, data.Scan0 + y * data.Stride + x * 3, bytes);
                }
            }

        }
        finally
        {
            Array.Clear(row);
            image.UnlockBits(data);
        }
        Invalidate();
    }

    /// <summary>Release the rendered image. The caller clears its RGB24 buffer.</summary>
    internal void ClearImage()
    {
        image?.Dispose();
        image = null;
        Invalidate();
    }

    internal Color RenderedPixel(int x, int y) => image?.GetPixel(x, y) ?? Color.Empty;

    public void ApplyPalette(StudioPalette next)
    {
        palette = next;
        BackColor = next.Surface;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var area = ClientRectangle;
        if (area.Width <= 0 || area.Height <= 0) return;
        using var back = new SolidBrush(palette.Surface);
        e.Graphics.FillRectangle(back, area);
        if (image is null)
        {
            if (caption.Length > 0)
                TextRenderer.DrawText(e.Graphics, caption, Font, CaptionBounds(area),
                    palette.TextMuted, BackColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var fit = FitRect(area, image.Width, image.Height);
        e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        e.Graphics.DrawImage(image, fit);
        e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Default;
        if (ShowGuide)
        {
            using var pen = new Pen(palette.Accent, 1f);
            for (int i = 1; i < GuideDivisions; i++)
            {
                int x = fit.Left + fit.Width * i / GuideDivisions;
                int y = fit.Top + fit.Height * i / GuideDivisions;
                e.Graphics.DrawLine(pen, x, fit.Top, x, fit.Bottom - 1);
                e.Graphics.DrawLine(pen, fit.Left, y, fit.Right - 1, y);
            }
        }
    }

    private static Rectangle CaptionBounds(Rectangle area) =>
        new(area.X + 4, area.Y + 4, Math.Max(1, area.Width - 8), Math.Max(1, area.Height - 8));

    private static Rectangle FitRect(Rectangle area, int width, int height)
    {
        double scale = Math.Min((double)area.Width / width, (double)area.Height / height);
        int w = Math.Max(1, (int)Math.Round(width * scale, MidpointRounding.AwayFromZero));
        int h = Math.Max(1, (int)Math.Round(height * scale, MidpointRounding.AwayFromZero));
        return new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ClearImage();
        base.Dispose(disposing);
    }
}
