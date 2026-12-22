namespace HospitalUsers.Forms.CsiControls;

// HospitalUsers release/0.9.5 (UiTheme). This branch builds without the release UI assembly.
internal static class CsiDesign
{
    internal static readonly Color Navy = Color.FromArgb(0x1E, 0x29, 0x3B);
    internal static readonly Color Blue = Color.FromArgb(0x0F, 0x52, 0xBA);
    internal static readonly Color Teal = Color.FromArgb(0x0D, 0x7A, 0x72);
    internal static readonly Color Amber = Color.FromArgb(0xB4, 0x53, 0x09);
    internal static readonly Color Red = Color.FromArgb(0xDC, 0x26, 0x26);
    internal static readonly Color Stage = Color.FromArgb(0xF4, 0xF7, 0xFA);
    internal static readonly Color Separator = Color.FromArgb(0xE2, 0xE8, 0xF0);
    internal static readonly Color Muted = Color.FromArgb(0x47, 0x55, 0x69);
    internal static readonly Color InfoBg = Color.FromArgb(0xEB, 0xF3, 0xFF);

    internal const string RoomDisclaimer = "Tín hiệu theo phòng · Không xác định sự hiện diện";

    internal static Color TextColor(CsiTone tone) => tone switch
    {
        CsiTone.Live => Teal,
        CsiTone.Warning => Amber,
        // DangerHover keeps error text above 4.5:1 on the tinted badge and canvas.
        CsiTone.Error => Color.FromArgb(0xB9, 0x1C, 0x1C),
        _ => Navy
    };

    internal static Color DotColor(CsiTone tone) => tone switch
    {
        CsiTone.Live => Teal,
        CsiTone.Warning => Amber,
        CsiTone.Error => Red,
        _ => Muted
    };

    internal static Color BorderColor(CsiTone tone) =>
        tone == CsiTone.Neutral ? Separator : DotColor(tone);

    internal static Color SurfaceColor(CsiTone tone) => tone switch
    {
        CsiTone.Live => Color.FromArgb(0xE8, 0xF7, 0xEE),
        CsiTone.Warning => Color.FromArgb(0xFE, 0xF3, 0xC7),
        CsiTone.Error => Color.FromArgb(0xFE, 0xE2, 0xE2),
        _ => Stage
    };

    internal static Button PrimaryAction(string text)
    {
        var font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        var button = new Button
        {
            Text = text, AutoSize = true, Font = font, Cursor = Cursors.Hand,
            FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
            BackColor = Blue, ForeColor = Color.White,
            Padding = new Padding(10, 4, 10, 4), Margin = new Padding(5, 2, 5, 2)
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x0B, 0x3F, 0x91);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(0x08, 0x2E, 0x6B);
        // Native disabled text is dark even when ForeColor is white.
        button.EnabledChanged += (_, _) => button.BackColor = button.Enabled ? Blue : Separator;
        button.Disposed += (_, _) => font.Dispose();
        return button;
    }

    // Kích thước phông tính bằng point nên Windows tự hiển thị đúng theo DPI.
    // Điều khiển tạo phông phải tự giải phóng trong Dispose.
    internal static Font Body() => new("Segoe UI", 9.75f);
    internal static Font BodyBold() => new("Segoe UI", 8.5f, FontStyle.Bold);
    internal static Font Heading() => new("Segoe UI", 14f, FontStyle.Bold);
    internal static Font Value() => new("Segoe UI", 19f, FontStyle.Bold);

    internal static string StateText(string? code) => code switch
    {
        "quiet" => "Yên tĩnh",
        "motion" => "Chuyển động",
        "ambiguous" => "Chưa rõ",
        "offline" => "Mất tín hiệu",
        _ => "Chưa có đánh giá"
    };

    // Chạy lại căn chỉnh tùy biến sau khi Windows xử lý xong thay đổi DPI của cha,
    // tránh nhân đôi hệ số scale khi sự kiện đến trước lúc khung tự scale.
    internal static void OnDpiSettled(Control control, Action apply)
    {
        control.DpiChangedAfterParent += (_, _) =>
        {
            if (control.IsDisposed) return;
            if (!control.IsHandleCreated) { apply(); return; }
            try { control.BeginInvoke(new Action(() => { if (!control.IsDisposed) apply(); })); }
            catch (InvalidOperationException) { }
        };
    }
}

// Cho phép điều khiển cha ép chiều rộng gói văn bản xuống các điều khiển con khi bố cục đổi.
internal interface ICsiWrap
{
    void SetWrapWidth(int deviceWidth);
}
