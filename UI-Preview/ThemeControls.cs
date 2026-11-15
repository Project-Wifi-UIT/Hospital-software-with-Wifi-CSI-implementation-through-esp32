// Ve nut bam, o nhap, bieu tuong va bo cuc cho ban xem thu.
// Tinh lai kich thuoc khi cua so thay doi va giu noi dung nguoi dung da nhap.
using System.Drawing.Drawing2D;
using System.ComponentModel;

namespace HospitalManagement;

// Bang mau, font chu, bo goc va bo ve icon vector dung chung cho UI-Preview
internal static class Theme
{
    public static readonly Color Navy = Color.FromArgb(14, 47, 96);
    public static readonly Color Blue = Color.FromArgb(0, 110, 239);
    public static readonly Color Muted = Color.FromArgb(108, 125, 151);
    public static readonly Color Line = Color.FromArgb(218, 227, 240);
    public static readonly Color Background = Color.FromArgb(240, 247, 254);
    public static Font Font(float size = 11, bool bold = false) => new("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
    public static GraphicsPath Round(RectangleF r, float radius = 12)
    {
        var p = new GraphicsPath(); var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    public static void Icon(Graphics g, string name, RectangleF r, Color color)
    {
        var state = g.Save(); g.TranslateTransform(r.X, r.Y); g.ScaleTransform(r.Width / 24, r.Height / 24);
        using var p = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        switch (name)
        {
            case "mail": g.DrawRectangle(p, 2, 5, 20, 14); g.DrawLines(p, [new(2, 5), new(12, 13), new(22, 5)]); break;
            case "lock": g.DrawArc(p, 7, 2, 10, 13, 180, 180); g.DrawRectangle(p, 4, 10, 16, 12); g.DrawLine(p, 12, 15, 12, 18); break;
            case "person": g.DrawEllipse(p, 8, 2, 8, 8); g.DrawArc(p, 3, 12, 18, 18, 180, 180); g.DrawLine(p, 3, 21, 21, 21); break;
            case "phone": g.DrawLines(p, [new(5, 2), new(2, 6), new(5, 13), new(11, 19), new(18, 22), new(22, 18), new(17, 14), new(14, 17), new(7, 10), new(10, 7), new(5, 2)]); break;
            case "badge": g.DrawRectangle(p, 2, 5, 20, 15); g.DrawEllipse(p, 5, 8, 5, 5); g.DrawLine(p, 5, 16, 10, 16); g.DrawLine(p, 14, 9, 19, 9); g.DrawLine(p, 14, 13, 19, 13); g.DrawLine(p, 14, 17, 17, 17); break;
            case "building": g.DrawRectangle(p, 4, 2, 16, 20); for (int x = 8; x < 18; x += 6) for (int y = 6; y < 16; y += 5) g.DrawRectangle(p, x, y, 1, 1); g.DrawRectangle(p, 10, 18, 4, 4); break;
            case "clock": g.DrawEllipse(p, 2, 2, 20, 20); g.DrawLines(p, [new(12, 6), new(12, 12), new(17, 15)]); break;
            case "check": g.DrawLines(p, [new(4, 12), new(10, 18), new(21, 5)]); break;
            case "document": g.DrawRectangle(p, 5, 2, 14, 20); g.DrawLine(p, 9, 7, 15, 7); g.DrawLine(p, 9, 12, 15, 12); g.DrawLine(p, 9, 17, 13, 17); break;
            default: g.DrawEllipse(p, 2, 2, 20, 20); g.DrawLine(p, 12, 10, 12, 17); g.DrawEllipse(p, 11.5f, 6, 1, 1); break;
        }
        g.Restore(state);
    }
}

// Panel bat DoubleBuffered de giam nhap nhay khi ve lai
internal class CanvasPanel : Panel
{
    public CanvasPanel() { DoubleBuffered = true; }
}

// Khung the trang co do bong nhe chua noi dung form
internal sealed class CardPanel : CanvasPanel
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using var shadow = Theme.Round(new RectangleF(3, 6, Width - 7, Height - 7), 19);
        using var sb = new SolidBrush(Color.FromArgb(224, 234, 247)); g.FillPath(sb, shadow);
        using var path = Theme.Round(new RectangleF(1, 1, Width - 6, Height - 7), 18);
        using var white = new SolidBrush(Color.White); using var line = new Pen(Color.FromArgb(230, 237, 247));
        g.FillPath(white, path); g.DrawPath(line, path);
        base.OnPaint(e);
    }
}

// Nut bam tuy chinh ho tro trang thai hover/nhan va nut chinh/phu
internal sealed class ModernButton : Button
{
    [DefaultValue(true)] public bool Primary { get; set; } = true;
    private bool _hover, _down;
    public ModernButton()
    {
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
        Font = Theme.Font(11, true); UseVisualStyleBackColor = false; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
        var fill = Primary ? (_down ? Color.FromArgb(0, 79, 182) : _hover ? Color.FromArgb(0, 94, 218) : Theme.Blue) : _hover ? Color.FromArgb(239, 246, 255) : Color.White;
        if (!Enabled) fill = Primary ? Color.FromArgb(199, 214, 234) : Color.FromArgb(246, 248, 251);
        using var path = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), 10 * DeviceDpi / 96f);
        using var b = new SolidBrush(fill); g.FillPath(b, path);
        if (!Primary) { using var p = new Pen(Theme.Line); g.DrawPath(p, path); }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Primary ? Color.White : Theme.Blue : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (Focused && ShowFocusCues) { using var p = new Pen(Primary ? Color.White : Theme.Blue) { DashStyle = DashStyle.Dot }; using var f = Theme.Round(new RectangleF(5, 5, Width - 11, Height - 11), 7); g.DrawPath(p, f); }
    }
}

// O nhap lieu/ComboBox co icon ben trai, vien bao focus/loi va nut hien mat khau
internal sealed class InputSurface : CanvasPanel
{
    public readonly TextBox? Editor;
    public readonly ComboBox? Combo;
    private readonly Button? _eye;
    private readonly string _icon;
    [DefaultValue(false)] public bool Error { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string Value { get => Editor?.Text ?? Combo?.SelectedItem?.ToString() ?? ""; set { if (Editor is not null) Editor.Text = value; } }
    public InputSurface(string icon, string placeholder, bool password = false, string[]? choices = null)
    {
        _icon = icon; BackColor = Color.White;
        if (choices is null)
        {
            Editor = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.Font(), ForeColor = Theme.Navy, PlaceholderText = placeholder, UseSystemPasswordChar = password, AccessibleName = placeholder };
            Controls.Add(Editor); Editor.Enter += (_, _) => Invalidate(); Editor.Leave += (_, _) => Invalidate();
            if (password)
            {
                _eye = new Button { Text = "Hiện", FlatStyle = FlatStyle.Flat, Font = Theme.Font(9), ForeColor = Theme.Muted, BackColor = Color.White, Cursor = Cursors.Hand, AccessibleName = "Hiện hoặc ẩn mật khẩu" };
                _eye.FlatAppearance.BorderSize = 0; _eye.Click += (_, _) => { Editor.UseSystemPasswordChar = !Editor.UseSystemPasswordChar; _eye.Text = Editor.UseSystemPasswordChar ? "Hiện" : "Ẩn"; Editor.Focus(); }; Controls.Add(_eye);
            }
        }
        else
        {
            Combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Font = Theme.Font(), ForeColor = Theme.Navy, BackColor = Color.White, DrawMode = DrawMode.OwnerDrawFixed, AccessibleName = placeholder };
            Combo.Items.Add(placeholder); Combo.Items.AddRange(choices); Combo.SelectedIndex = 0;
            Combo.DrawItem += (_, e) => { if (e.Index < 0 || e.Graphics is not { } graphics) return; using var bg = new SolidBrush(e.State.HasFlag(DrawItemState.Selected) && e.Index > 0 ? Color.FromArgb(234, 243, 255) : Color.White); graphics.FillRectangle(bg, e.Bounds); TextRenderer.DrawText(graphics, Combo!.Items[e.Index]?.ToString(), Combo.Font, e.Bounds, e.Index == 0 ? Theme.Muted : Theme.Navy, TextFormatFlags.VerticalCenter | TextFormatFlags.Left); };
            Combo.Enter += (_, _) => Invalidate(); Combo.Leave += (_, _) => Invalidate(); Controls.Add(Combo);
        }
        Click += (_, _) => { if (Editor is not null) Editor.Focus(); else Combo?.Focus(); };
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e); var s = DeviceDpi / 96f; int left = (int)(44 * s), eyeW = _eye is null ? 0 : (int)(50 * s);
        if (Editor is not null) Editor.SetBounds(left, (Height - Editor.PreferredHeight) / 2, Math.Max(10, Width - left - (int)(12 * s) - eyeW), Editor.PreferredHeight);
        if (_eye is not null) _eye.SetBounds(Width - eyeW - (int)(6 * s), (int)(5 * s), eyeW, Height - (int)(10 * s));
        if (Combo is not null) { Combo.ItemHeight = (int)(25 * s); Combo.SetBounds(left, (Height - Combo.PreferredHeight) / 2, Math.Max(10, Width - left - (int)(12 * s)), Combo.PreferredHeight); }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var s = DeviceDpi / 96f;
        using var path = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), 9 * s);
        using var pen = new Pen(Error ? Color.FromArgb(208, 59, 65) : ContainsFocus ? Theme.Blue : Theme.Line, ContainsFocus ? 1.8f : 1);
        g.DrawPath(pen, path); if (_icon.Length > 0) Theme.Icon(g, _icon, new RectangleF(14 * s, (Height - 20 * s) / 2, 20 * s, 20 * s), ContainsFocus ? Theme.Blue : Theme.Muted);
    }
}

// Nhom nhan tieu de bat buoc (*) va InputSurface di kem
internal sealed class Field : CanvasPanel
{
    public InputSurface Input { get; }
    private readonly Label _label;
    public Field(string name, string icon, string placeholder, bool password = false, string[]? choices = null)
    {
        BackColor = Color.White;
        _label = new Label { Text = name + " *", Font = Theme.Font(10, true), ForeColor = Theme.Navy, AutoSize = false };
        Input = new InputSurface(icon, placeholder, password, choices); Controls.Add(_label); Controls.Add(Input);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); var s = DeviceDpi / 96f; _label.SetBounds(0, 0, Width, (int)(22 * s)); Input.SetBounds(0, (int)(26 * s), Width, (int)(46 * s)); }
}

// Thanh tien trinh 3 buoc dang ky tai khoan
internal sealed class Stepper : CanvasPanel
{
    [DefaultValue(0)] public int Step { get; set; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var s = DeviceDpi / 96f; var r = 17 * s;
        string[] names = ["Thông tin cá nhân", "Xác thực danh tính", "Hoàn tất, chờ duyệt"];
        using var font = Theme.Font(9, true); using var numberFont = Theme.Font(11, true);
        for (int i = 0; i < 3; i++)
        {
            float cx = Width * (i + .5f) / 3, cy = 20 * s;
            if (i < 2) { using var line = new Pen(i + 1 < Step ? Theme.Blue : Theme.Line, 2 * s); g.DrawLine(line, cx + r + 10 * s, cy, cx + Width / 3f - r - 10 * s, cy); }
            using var b = new SolidBrush(i + 1 <= Step ? Theme.Blue : Color.White); using var p = new Pen(i + 1 <= Step ? Theme.Blue : Theme.Line, 1.5f);
            g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2); g.DrawEllipse(p, cx - r, cy - r, r * 2, r * 2);
            if (i + 1 < Step) Theme.Icon(g, "check", new RectangleF(cx - 9 * s, cy - 9 * s, 18 * s, 18 * s), Color.White);
            else TextRenderer.DrawText(g, (i + 1).ToString(), numberFont, Rectangle.Round(new RectangleF(cx - r, cy - r, 2 * r, 2 * r)), i + 1 <= Step ? Color.White : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, names[i], font, new Rectangle((int)(i * Width / 3f), (int)(43 * s), Width / 3, (int)(28 * s)), i + 1 <= Step ? Theme.Blue : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }
    }
}

// Vong tron bieu tuong minh hoa cho man hinh OTP va cho duyet
internal sealed class Illustration : CanvasPanel
{
    [DefaultValue("mail")] public string Kind { get; set; } = "mail";
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var size = Math.Min(Height - 8, Width - 8); var x = (Width - size) / 2f;
        using var b = new SolidBrush(Color.FromArgb(231, 243, 255)); g.FillEllipse(b, x, 4, size, size);
        Theme.Icon(g, Kind, new RectangleF(x + size * .28f, 4 + size * .28f, size * .44f, size * .44f), Theme.Blue);
        if (Kind == "document") { using var blue = new SolidBrush(Color.FromArgb(206, 229, 255)); g.FillEllipse(blue, x + size * .63f, size * .64f, size * .3f, size * .3f); Theme.Icon(g, "clock", new RectangleF(x + size * .66f, size * .67f, size * .24f, size * .24f), Theme.Blue); }
    }
}

// Hop thong bao thong tin hoac canh bao mau vang
internal sealed class Notice : CanvasPanel
{
    [DefaultValue("")] public string Caption { get; set; } = "";
    [DefaultValue(false)] public bool Warning { get; set; }
    public Notice() { Font = Theme.Font(10); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var s = DeviceDpi / 96f;
        using var path = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 10 * s); using var b = new SolidBrush(Warning ? Color.FromArgb(255, 248, 232) : Color.FromArgb(239, 247, 255)); g.FillPath(b, path);
        Theme.Icon(g, "info", new RectangleF(16 * s, (Height - 22 * s) / 2, 22 * s, 22 * s), Warning ? Color.FromArgb(178, 113, 0) : Theme.Blue);
        TextRenderer.DrawText(g, Caption, Font, new Rectangle((int)(52 * s), (int)(10 * s), Math.Max(10, Width - (int)(68 * s)), Height - (int)(20 * s)), Warning ? Color.FromArgb(156, 103, 0) : Theme.Navy, TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter);
    }
}

// Bo sap xep cac khoi giao dien theo chieu doc co tinh lai chieu cao
// Layout is recalculated on resize without replacing controls or losing their values.
internal sealed class PageStack : CanvasPanel
{
    private readonly List<(Control control, Func<int, int> height, int gap)> _blocks = [];
    public int NaturalHeight { get; private set; }
    public PageStack() { BackColor = Color.White; }
    public void Block(Control c, int height, int gap = 12) => Block(c, _ => height, gap);
    public void Block(Control c, Func<int, int> height, int gap = 12) { _blocks.Add((c, height, gap)); Controls.Add(c); }
    public void Arrange(int width)
    {
        var s = DeviceDpi / 96f; int y = 0; SuspendLayout();
        foreach (var (c, height, gap) in _blocks) { int h = (int)Math.Ceiling(height((int)(width / s)) * s); c.SetBounds(0, y, width, h); y += h + (int)(gap * s); }
        NaturalHeight = Math.Max(1, y); Size = new Size(width, NaturalHeight); ResumeLayout();
    }
}

// Luoi chia 2 cot tu dong chuyen 1 cot khi cua so hep
internal sealed class FieldGrid : CanvasPanel
{
    [DefaultValue(false)] public bool ForceSingleColumn { get; set; }
    public readonly List<Field> Fields = [];
    public void Add(Field f) { Fields.Add(f); Controls.Add(f); }
    public int HeightFor(int width) => (ForceSingleColumn || width < 460 ? Fields.Count : (Fields.Count + 1) / 2) * 78;
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e); var s = DeviceDpi / 96f; int columns = ForceSingleColumn || Width / s < 460 ? 1 : 2, gap = (int)(22 * s), cell = (Width - gap * (columns - 1)) / columns;
        for (int i = 0; i < Fields.Count; i++) Fields[i].SetBounds(i % columns * (cell + gap), i / columns * (int)(78 * s), cell, (int)(74 * s));
    }
}

// Cum 6 o nhap ma OTP ho tro tu chuyen o, Backspace va dan chuoi 6 so
internal sealed class OtpInput : CanvasPanel
{
    private readonly InputSurface[] _boxes = new InputSurface[6];
    public string Value => string.Concat(_boxes.Select(x => x.Value));
    public OtpInput()
    {
        for (int i = 0; i < 6; i++)
        {
            int index = i;
            var box = new InputSurface("", "") { TabIndex = i }; var t = box.Editor!; t.MaxLength = 1; t.TextAlign = HorizontalAlignment.Center; t.Font = Theme.Font(21, true); t.AccessibleName = $"Chữ số xác thực {i + 1}";
            t.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar)) e.Handled = true; };
            t.TextChanged += (_, _) => { if (t.Text.Length == 1 && index < 5) _boxes[index + 1].Editor!.Focus(); };
            t.KeyDown += (_, e) =>
            {
                if (e.Control && e.KeyCode == Keys.V) { if (Clipboard.ContainsText()) PasteDigits(Clipboard.GetText()); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Back && t.Text.Length == 0 && index > 0) { _boxes[index - 1].Value = ""; _boxes[index - 1].Editor!.Focus(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Left && index > 0) { _boxes[index - 1].Editor!.Focus(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Right && index < 5) { _boxes[index + 1].Editor!.Focus(); e.SuppressKeyPress = true; }
            };
            _boxes[i] = box; Controls.Add(box);
        }
    }
    public void PasteDigits(string text)
    {
        var digits = new string(text.Where(char.IsAsciiDigit).Take(6).ToArray());
        for (int i = 0; i < 6; i++) _boxes[i].Value = i < digits.Length ? digits[i].ToString() : "";
        _boxes[Math.Min(5, digits.Length)].Editor!.Focus();
    }
    public void FocusFirst() => _boxes[0].Editor!.Focus();
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e); var s = DeviceDpi / 96f; int gap = (int)(12 * s), bw = Math.Min((int)(64 * s), (Width - gap * 5) / 6), x = (Width - bw * 6 - gap * 5) / 2;
        for (int i = 0; i < 6; i++)
        {
            var b = _boxes[i]; if (b is null) continue; b.SetBounds(x + i * (bw + gap), 0, bw, Height);
            var t = b.Editor!; t.SetBounds((int)(7 * s), (Height - t.PreferredHeight) / 2, bw - (int)(14 * s), t.PreferredHeight);
        }
    }
}
