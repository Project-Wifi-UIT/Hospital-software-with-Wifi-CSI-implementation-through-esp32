using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HospitalUsers.UI;

/// <summary>
/// Centralized light clinical visual theme, typography, DPI helpers, and grid styling
/// for the HospitalUsers WinForms client.
/// </summary>
public static class UiTheme
{
    // --- Surface & Border Palette ---
    public static readonly Color CanvasBg = Color.FromArgb(0xF4, 0xF7, 0xFA);         // #F4F7FA
    public static readonly Color CardBg = Color.FromArgb(0xFF, 0xFF, 0xFF);           // #FFFFFF
    public static readonly Color SurfaceSubtle = Color.FromArgb(0xF8, 0xFA, 0xFC);    // #F8FAFC
    public static readonly Color BorderSubtle = Color.FromArgb(0xE2, 0xE8, 0xF0);     // #E2E8F0
    public static readonly Color BorderHover = Color.FromArgb(0xCB, 0xD5, 0xE1);      // #CBD5E1
    public static readonly Color BorderFocus = Color.FromArgb(0x0F, 0x52, 0xBA);      // #0F52BA

    // --- Navigation Sidebar Palette ---
    public static readonly Color SidebarBg = Color.FromArgb(0x0F, 0x29, 0x42);        // #0F2942
    public static readonly Color SidebarHover = Color.FromArgb(0x19, 0x3A, 0x5C);     // #193A5C
    public static readonly Color SidebarActiveBg = Color.FromArgb(0x1E, 0x49, 0x76);  // #1E4976
    public static readonly Color SidebarText = Color.FromArgb(0xE2, 0xE8, 0xF0);      // #E2E8F0

    // --- Brand & Action Palette ---
    public static readonly Color Primary = Color.FromArgb(0x0F, 0x52, 0xBA);          // #0F52BA
    public static readonly Color PrimaryHover = Color.FromArgb(0x0B, 0x3F, 0x91);     // #0B3F91
    public static readonly Color PrimaryPressed = Color.FromArgb(0x08, 0x2E, 0x6B);   // #082E6B
    public static readonly Color TealAccent = Color.FromArgb(0x0D, 0x7A, 0x72);       // #0D7A72

    // --- Secondary / Interactive Neutrals ---
    public static readonly Color SecondaryHover = Color.FromArgb(0xF1, 0xF5, 0xF9);   // #F1F5F9
    public static readonly Color SecondaryPressed = Color.FromArgb(0xE2, 0xE8, 0xF0); // #E2E8F0

    // --- Typography Palette ---
    public static readonly Color TextPrimary = Color.FromArgb(0x1E, 0x29, 0x3B);      // #1E293B
    public static readonly Color TextSecondary = Color.FromArgb(0x47, 0x55, 0x69);    // #475569
    public static readonly Color TextMuted = Color.FromArgb(0x64, 0x74, 0x8B);        // #64748B

    // --- Semantic Status Palette ---
    public static readonly Color SuccessBg = Color.FromArgb(0xE8, 0xF7, 0xEE);        // #E8F7EE
    public static readonly Color SuccessText = Color.FromArgb(0x15, 0x80, 0x3D);      // #15803D
    public static readonly Color WarningBg = Color.FromArgb(0xFE, 0xF3, 0xC7);        // #FEF3C7
    public static readonly Color WarningText = Color.FromArgb(0xB4, 0x53, 0x09);      // #B45309
    public static readonly Color DangerBg = Color.FromArgb(0xFE, 0xE2, 0xE2);         // #FEE2E2
    public static readonly Color DangerText = Color.FromArgb(0xDC, 0x26, 0x26);       // #DC2626
    public static readonly Color DangerHover = Color.FromArgb(0xB9, 0x1C, 0x1C);      // #B91C1C
    public static readonly Color DangerPressed = Color.FromArgb(0x99, 0x1B, 0x1B);    // #991B1B
    public static readonly Color DangerBorder = Color.FromArgb(0xFC, 0xA5, 0xA5);     // #FCA5A5
    public static readonly Color InfoBg = Color.FromArgb(0xEB, 0xF3, 0xFF);           // #EBF3FF
    public static readonly Color InfoText = Color.FromArgb(0x0F, 0x52, 0xBA);         // #0F52BA

    // --- DataGridView & Disabled States ---
    public static readonly Color GridLineHorizontal = Color.FromArgb(0xED, 0xF2, 0xF7); // #EDF2F7
    public static readonly Color SelectionBg = Color.FromArgb(0xEB, 0xF3, 0xFF);        // #EBF3FF
    public static readonly Color SelectionText = Color.FromArgb(0x0F, 0x29, 0x42);      // #0F2942
    public static readonly Color DisabledBg = Color.FromArgb(0xF1, 0xF5, 0xF9);         // #F1F5F9
    public static readonly Color DisabledText = Color.FromArgb(0x94, 0xA3, 0xB8);       // #94A3B8
    public static readonly Color DisabledBorder = Color.FromArgb(0xE2, 0xE8, 0xF0);     // #E2E8F0

    // --- Typography Hierarchy (Segoe UI) ---
    public static readonly Font PageTitle = new("Segoe UI", 19f, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font SectionTitle = new("Segoe UI", 12.5f, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font Body = new("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font LabelBold = new("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font Caption = new("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font BadgeFont = new("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point);

    // Tracks styled DataGridView instances so CellPainting is attached at most once.
    private static readonly ConditionalWeakTable<DataGridView, object> StyledGrids = new();
    private static readonly PropertyInfo? DoubleBufferedProperty =
        typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// Returns the DPI scale factor relative to 96 DPI for the given control.
    /// </summary>
    public static float GetDpiScale(Control? control)
    {
        if (control is null || control.DeviceDpi <= 0)
        {
            return 1f;
        }

        return control.DeviceDpi / 96f;
    }

    /// <summary>
    /// Scales a logical integer pixel measurement (at 96 DPI) to the control's current DPI.
    /// </summary>
    public static int Scale(Control? control, int logicalPx)
        => (int)Math.Round(logicalPx * GetDpiScale(control));

    /// <summary>
    /// Scales a logical floating-point pixel measurement (at 96 DPI) to the control's current DPI.
    /// </summary>
    public static float ScaleF(Control? control, float logicalPx)
        => logicalPx * GetDpiScale(control);

    /// <summary>
    /// Creates an anti-aliased rounded rectangle path safely clamping the radius to the bounds.
    /// </summary>
    public static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 0f || bounds.Height <= 0f)
        {
            return path;
        }

        float maxRadius = Math.Min(bounds.Width, bounds.Height) / 2f;
        float r = Math.Clamp(radius, 0f, maxRadius);
        if (r <= 0.01f)
        {
            path.AddRectangle(bounds);
            return path;
        }

        float diameter = r * 2f;
        var arc = new RectangleF(bounds.X, bounds.Y, diameter, diameter);

        // Top-left
        path.AddArc(arc, 180f, 90f);

        // Top-right
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270f, 90f);

        // Bottom-right
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0f, 90f);

        // Bottom-left
        arc.X = bounds.X;
        path.AddArc(arc, 90f, 90f);

        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Linearly interpolates between two ARGB colors with clamping on <paramref name="t"/>.
    /// </summary>
    public static Color BlendColor(Color from, Color to, float t)
    {
        float clamped = Math.Clamp(t, 0f, 1f);
        int a = (int)Math.Round(from.A + (to.A - from.A) * clamped);
        int r = (int)Math.Round(from.R + (to.R - from.R) * clamped);
        int g = (int)Math.Round(from.G + (to.G - from.G) * clamped);
        int b = (int)Math.Round(from.B + (to.B - from.B) * clamped);
        return Color.FromArgb(a, r, g, b);
    }

    /// <summary>
    /// Applies the clean clinical table style to a <see cref="DataGridView"/>:
    /// no vertical lines, thin horizontal dividers (#EDF2F7), 40px rows, 42px header (#F8FAFC),
    /// and soft blue selection (#EBF3FF / #0F2942).
    /// </summary>
    public static void StyleDataGridView(DataGridView grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        DoubleBufferedProperty?.SetValue(grid, true);

        int padX = Scale(grid, 12);
        int rowHeight = Scale(grid, 40);
        int headerHeight = Scale(grid, 42);

        grid.BackgroundColor = CardBg;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.GridColor = GridLineHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.RowHeadersVisible = false;
        grid.AllowUserToResizeRows = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;

        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = headerHeight;

        grid.RowTemplate.Height = rowHeight;
        foreach (DataGridViewRow row in grid.Rows)
        {
            row.Height = rowHeight;
        }

        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = SurfaceSubtle,
            ForeColor = TextSecondary,
            Font = LabelBold,
            SelectionBackColor = SurfaceSubtle,
            SelectionForeColor = TextSecondary,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(padX, 0, padX, 0),
            WrapMode = DataGridViewTriState.False
        };

        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = CardBg,
            ForeColor = TextPrimary,
            Font = Body,
            SelectionBackColor = SelectionBg,
            SelectionForeColor = SelectionText,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(padX, 0, padX, 0),
            WrapMode = DataGridViewTriState.False
        };

        grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = CardBg,
            ForeColor = TextPrimary,
            SelectionBackColor = SelectionBg,
            SelectionForeColor = SelectionText
        };

        if (!StyledGrids.TryGetValue(grid, out _))
        {
            StyledGrids.Add(grid, new object());
            grid.CellPainting += OnStyledGridCellPainting;
        }
    }

    /// <summary>
    /// Applies consistent clinical typography and colors to a standard <see cref="ComboBox"/>.
    /// </summary>
    public static void StyleComboBox(ComboBox combo)
    {
        ArgumentNullException.ThrowIfNull(combo);
        combo.Font = Body;
        combo.ForeColor = TextPrimary;
        combo.BackColor = CardBg;
        combo.FlatStyle = FlatStyle.Standard;
    }

    /// <summary>
    /// Styles a dynamically created standard <see cref="Button"/> to match the clinical palette.
    /// </summary>
    public static void StyleFlatButton(Button button, HospitalButtonVariant variant = HospitalButtonVariant.Secondary)
    {
        ArgumentNullException.ThrowIfNull(button);
        button.FlatStyle = FlatStyle.Flat;
        button.Font = LabelBold;
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor = false;

        switch (variant)
        {
            case HospitalButtonVariant.Primary:
                button.BackColor = Primary;
                button.ForeColor = Color.White;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = PrimaryHover;
                break;
            case HospitalButtonVariant.Danger:
                button.BackColor = DangerText;
                button.ForeColor = Color.White;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = DangerHover;
                break;
            case HospitalButtonVariant.Ghost:
                button.BackColor = Color.Transparent;
                button.ForeColor = TextSecondary;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = SecondaryHover;
                break;
            default:
                button.BackColor = CardBg;
                button.ForeColor = TextPrimary;
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = BorderSubtle;
                button.FlatAppearance.MouseOverBackColor = SecondaryHover;
                break;
        }
    }

    private static void OnStyledGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex != -1 || e.ColumnIndex < 0 || e.Graphics is null)
        {
            return;
        }

        e.PaintBackground(e.CellBounds, false);
        e.PaintContent(e.CellBounds);

        using var borderPen = new Pen(BorderSubtle, 1f);
        e.Graphics.DrawLine(
            borderPen,
            e.CellBounds.Left,
            e.CellBounds.Bottom - 1,
            e.CellBounds.Right - 1,
            e.CellBounds.Bottom - 1);

        e.Handled = true;
    }
}
