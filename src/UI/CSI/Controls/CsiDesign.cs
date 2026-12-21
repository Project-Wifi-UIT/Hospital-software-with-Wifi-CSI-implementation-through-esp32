namespace HospitalUsers.Forms.CsiControls;

// Bảng màu, phông chữ và văn bản dùng chung theo design-system.md.
internal static class CsiDesign
{
    internal static readonly Color Navy = Color.FromArgb(21, 49, 89);         // #153159
    internal static readonly Color Blue = Color.FromArgb(0, 108, 239);        // #006CEF
    internal static readonly Color Teal = Color.FromArgb(0, 112, 98);         // #007062
    internal static readonly Color Amber = Color.FromArgb(148, 82, 8);        // #945208
    internal static readonly Color Red = Color.FromArgb(184, 48, 62);         // #B8303E
    internal static readonly Color Stage = Color.FromArgb(242, 247, 253);     // #F2F7FD
    internal static readonly Color Separator = Color.FromArgb(214, 229, 247); // #D6E5F7
    internal static readonly Color Muted = Color.FromArgb(88, 104, 128);      // xám xanh, tương phản >= 4.5:1 trên nền trắng

    internal const string RoomDisclaimer = "Tín hiệu theo phòng · Không xác định sự hiện diện";

    internal static Color TextColor(CsiTone tone) => tone switch
    {
        CsiTone.Live => Teal,
        CsiTone.Warning => Amber,
        CsiTone.Error => Red,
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

    internal static Color SurfaceColor(CsiTone tone) =>
        tone == CsiTone.Neutral ? Stage : Tint(DotColor(tone), 0.88f);

    // Pha màu với nền trắng để tạo nền nhạt cho huy hiệu.
    internal static Color Tint(Color color, float amount) => Color.FromArgb(
        (int)Math.Round(color.R + (255 - color.R) * amount),
        (int)Math.Round(color.G + (255 - color.G) * amount),
        (int)Math.Round(color.B + (255 - color.B) * amount));

    // Kích thước phông tính bằng point nên Windows tự hiển thị đúng theo DPI.
    // Điều khiển tạo phông phải tự giải phóng trong Dispose.
    internal static Font Body() => new("Segoe UI", 10f);
    internal static Font BodyBold() => new("Segoe UI", 10f, FontStyle.Bold);
    internal static Font Heading() => new("Segoe UI", 14f, FontStyle.Bold);
    internal static Font Value() => new("Segoe UI", 20f, FontStyle.Bold);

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
