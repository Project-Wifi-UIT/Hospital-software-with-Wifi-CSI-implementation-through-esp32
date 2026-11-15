// Tao cac man hinh xem thu va chuyen qua lai giua chung.
// Du lieu va ma xac thuc chi la mo phong; co the chup nhieu kich thuoc cua so.
using System.Drawing.Drawing2D;

namespace HospitalManagement;

public sealed class MainForm : Form
{
    private enum Screen { Login, Register, RegisterOtp, Waiting, LoginOtp }
    private readonly CanvasPanel _sidebar = new();
    private readonly CanvasPanel _host = new() { AutoScroll = true, BackColor = Theme.Background };
    private readonly CardPanel _card = new() { BackColor = Theme.Background };
    private readonly Dictionary<string, string> _values = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Image? _reference;
    private PageStack _page = null!;
    private Screen _screen;
    private Label? _status, _countdown;
    private ModernButton? _resend;
    private OtpInput? _otp;
    private int _seconds, _resendSeconds;
    private bool _terms, _remember = true, _arranging;
    private DateTime _registeredAt;

    // Khoi tao cua so xem thu, tai anh ben trai va gan su kien resize/timer
    public MainForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        Font = Theme.Font(); Text = "Hệ thống quản lý bệnh viện";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(U(600), U(440)); ClientSize = new Size(1320, 860);
        BackColor = Theme.Background; DoubleBuffered = true;
        string file = Path.Combine(AppContext.BaseDirectory, "Assets", "hospital-reference.png");
        if (File.Exists(file)) { using var original = Image.FromFile(file); _reference = new Bitmap(original); }
        _sidebar.Paint += PaintSidebar;
        _host.Controls.Add(_card); Controls.Add(_sidebar); Controls.Add(_host);
        _host.SizeChanged += (_, _) => Arrange();
        Resize += (_, _) => ArrangeShell();
        DpiChanged += (_, _) => { MinimumSize = new Size(U(600), U(440)); ArrangeShell(); };
        _timer.Tick += (_, _) => { if (_seconds > 0) _seconds--; if (_resendSeconds > 0) _resendSeconds--; UpdateCountdown(); };
        Navigate(Screen.Login); ArrangeShell();
    }

    // Quy doi don vi pixel theo DPI hien tai
    private int U(float value) => (int)Math.Round(value * DeviceDpi / 96f);
    // An/hien panel anh ben trai va can giua khung noi dung khi doi kich thuoc
    private void ArrangeShell()
    {
        if (_page is null || WindowState == FormWindowState.Minimized) return;
        int w = ClientSize.Width, h = ClientSize.Height;
        bool showSidebar = w >= U(900);
        int side = showSidebar ? Math.Min(U(490), Math.Min((int)(w * .34), (int)(h * .58))) : 0;
        _sidebar.Visible = showSidebar; _sidebar.SetBounds(0, 0, side, h); _sidebar.Invalidate();
        _arranging = true;
        _host.SetBounds(side, 0, w - side, h);
        _arranging = false; Arrange();
    }

    // Tinh chieu rong/cao the trang theo man hinh dang xem va cap nhat cuon doc
    private void Arrange()
    {
        if (_page is null || _arranging || _host.ClientSize.Width < 100) return;
        _arranging = true;
        _host.SuspendLayout();
        try
        {
            int max = U(_screen == Screen.Register ? 820 : _screen == Screen.Waiting ? 740 : 680);
            int margin = U(_host.ClientSize.Width < U(600) ? 16 : 28);
            int width = Math.Max(U(300), Math.Min(max, _host.ClientSize.Width - margin * 2 - SystemInformation.VerticalScrollBarWidth));
            int pad = U(width < U(540) ? 22 : 36);
            foreach (var grid in _page.Controls.OfType<FieldGrid>()) grid.ForceSingleColumn = ClientSize.Width < U(800);
            _page.Arrange(width - pad * 2);
            int height = _page.NaturalHeight + U(_screen == Screen.Register ? 20 : 40);
            int top = Math.Max(U(18), (_host.ClientSize.Height - height) / 2);
            _host.AutoScrollMinSize = height + U(36) > _host.ClientSize.Height ? new Size(0, height + U(36)) : Size.Empty;
            _card.SetBounds(Math.Max(margin, (_host.ClientSize.Width - width) / 2) + _host.AutoScrollPosition.X, top + _host.AutoScrollPosition.Y, width, height);
            _page.Location = new Point(pad, U(_screen == Screen.Register ? 9 : 18));
            _card.Invalidate();
        }
        finally { _host.ResumeLayout(true); _arranging = false; }
    }

    // Ve anh minh hoa ben trai hoac to nen xanh nhat neu khong co file anh
    private void PaintSidebar(object? sender, PaintEventArgs e)
    {
        if (_reference is not null)
        {
            // One continuous image, repainted at every size; no background tiling.
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(_reference, _sidebar.ClientRectangle, new Rectangle(0, 0, 564, _reference.Height), GraphicsUnit.Pixel);
        }
        else e.Graphics.Clear(Color.FromArgb(215, 236, 255));
    }

    // Chuyen doi giua cac man hinh xem thu va dat lai trang thai tam
    private void Navigate(Screen screen)
    {
        _timer.Stop(); AcceptButton = null; _status = null; _countdown = null; _resend = null; _otp = null;
        if (_page is not null) { _card.Controls.Remove(_page); _page.Dispose(); }
        _screen = screen; _host.AutoScrollPosition = Point.Empty;
        _page = new PageStack(); _card.Controls.Add(_page);
        if (screen == Screen.LoginOtp)
            _page.Block(Link("←  Quay lại", () => Navigate(screen == Screen.RegisterOtp ? Screen.Register : Screen.Login)), 26, 8);

        if (screen == Screen.Login) BuildLogin();
        else if (screen == Screen.Register) BuildRegister();
        else if (screen == Screen.Waiting) BuildWaiting();
        else BuildOtp(screen == Screen.RegisterOtp);
        ArrangeShell();
        if (IsHandleCreated) BeginInvoke(new Action(() => _host.AutoScrollPosition = Point.Empty));
    }

    // Cac ham dung nhanh control van ban, tieu de, nut bam, o nhap va thanh chia
    private Label TextBlock(string text, float size = 11, bool bold = false, bool center = false, Color? color = null) =>
        new() { Text = text, Font = Theme.Font(size, bold), ForeColor = color ?? Theme.Navy, TextAlign = center ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft, BackColor = Color.White, UseMnemonic = false };

    private void Paragraph(string text, float size = 11, bool bold = false, bool center = false, Color? color = null, int gap = 12)
    {
        var label = TextBlock(text, size, bold, center, color);
        _page.Block(label, width => Math.Max(24, (int)Math.Ceiling(TextRenderer.MeasureText(text, label.Font, new Size(U(width), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height * 96f / DeviceDpi) + 6), gap);
    }
    private void Header(string title, string description)
    {
        Paragraph(title, 23, true, true, gap: 4);
        Paragraph(description, 10, center: true, color: Theme.Muted, gap: 18);
    }
    private ModernButton Button(string text, Action action, bool primary = true)
    {
        var b = new ModernButton { Text = text, Primary = primary, BackColor = Color.White, AccessibleName = text };
        b.Click += (_, _) => action(); return b;
    }
    private LinkLabel Link(string text, Action action, bool center = false)
    {
        var link = new LinkLabel { Text = text, Font = Theme.Font(10), LinkColor = Theme.Blue, ActiveLinkColor = Theme.Navy, LinkBehavior = LinkBehavior.HoverUnderline, TextAlign = center ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft, BackColor = Color.White, Cursor = Cursors.Hand, AccessibleName = text };
        link.LinkClicked += (_, _) => action(); return link;
    }
    private Field Field(string key, string name, string icon, string placeholder, bool password = false, string[]? choices = null)
    {
        var f = new Field(name, icon, placeholder, password, choices);
        if (f.Input.Editor is { } editor)
        {
            if (_values.TryGetValue(key, out var v)) editor.Text = v;
            editor.TextChanged += (_, _) => { _values[key] = editor.Text; f.Input.Error = false; f.Input.Invalidate(); if (_status is not null) _status.Text = ""; };
        }
        else if (f.Input.Combo is { } combo)
        {
            if (_values.TryGetValue(key, out var v) && combo.Items.Contains(v)) combo.SelectedItem = v;
            combo.SelectedIndexChanged += (_, _) => _values[key] = combo.SelectedItem?.ToString() ?? "";
        }
        return f;
    }
    private void Status()
    {
        _status = TextBlock("", 10, color: Color.FromArgb(186, 65, 65)); _status.AccessibleRole = AccessibleRole.StaticText;
        _page.Block(_status, _ => string.IsNullOrEmpty(_status.Text) ? 0 : 30, 0);
        _status.TextChanged += (_, _) => Arrange();
    }
    private void Divider()
    {
        var row = new CanvasPanel { BackColor = Color.White };
        row.Paint += (_, e) => { using var p = new Pen(Theme.Line); int middle = row.Height / 2, gap = U(30); e.Graphics.DrawLine(p, 0, middle, row.Width / 2 - gap, middle); e.Graphics.DrawLine(p, row.Width / 2 + gap, middle, row.Width, middle); TextRenderer.DrawText(e.Graphics, "hoặc", row.Font, row.ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); };
        _page.Block(row, 28, 12);
    }
    private CanvasPanel Actions(ModernButton left, ModernButton right)
    {
        var row = new CanvasPanel { BackColor = Color.White }; row.Controls.Add(left); row.Controls.Add(right);
        row.Resize += (_, _) => { int gap = U(14), w = (row.Width - gap) / 2; left.SetBounds(0, 0, w, row.Height); right.SetBounds(w + gap, 0, w, row.Height); };
        return row;
    }

    // Dung giao dien man hinh dang nhap xem thu
    private void BuildLogin()
    {
        Header("Đăng nhập", "Truy cập hệ thống quản lý bệnh viện");
        var email = Field("loginEmail", "Email nội bộ / Mã nhân viên", "mail", "Email nội bộ hoặc mã nhân viên");
        var pass = Field("loginPass", "Mật khẩu", "lock", "Nhập mật khẩu", true);
        _page.Block(email, 74, 16); _page.Block(pass, 74, 12);
        var row = new CanvasPanel { BackColor = Color.White };
        var remember = new CheckBox { Text = "Ghi nhớ đăng nhập", Checked = _remember, Font = Theme.Font(10), ForeColor = Theme.Navy, AutoSize = false };
        remember.CheckedChanged += (_, _) => _remember = remember.Checked;
        var forgot = Link("Quên mật khẩu?", () => MessageBox.Show(this, "Chức năng khôi phục mật khẩu sẽ được bổ sung trong giai đoạn xử lý nghiệp vụ.", "Khôi phục mật khẩu", MessageBoxButtons.OK, MessageBoxIcon.Information));
        forgot.TextAlign = ContentAlignment.MiddleRight; row.Controls.Add(remember); row.Controls.Add(forgot);
        row.Resize += (_, _) => { remember.SetBounds(0, 0, row.Width / 2, row.Height); forgot.SetBounds(row.Width / 2, 0, row.Width / 2, row.Height); };
        _page.Block(row, 32, 12); Status();
        var submit = Button("Đăng nhập", () =>
        {
            var empty = new[] { email, pass }.FirstOrDefault(f => string.IsNullOrWhiteSpace(f.Input.Value));
            if (empty is not null) { empty.Input.Error = true; empty.Input.Invalidate(); empty.Input.Editor!.Focus(); _status!.Text = "Vui lòng nhập thông tin đăng nhập để tiếp tục xem trước."; return; }
            Navigate(Screen.LoginOtp);
        });
        AcceptButton = submit; _page.Block(submit, 48, 12); Divider();
        _page.Block(Button("Đăng ký tài khoản mới", () => Navigate(Screen.Register), false), 48, 10);
        _page.Block(Link("Xem thử với tài khoản mẫu", () => { _values["loginEmail"] = "nguyenvana@hospital.vn"; _values["loginPass"] = "Hospital@2026"; Navigate(Screen.LoginOtp); }, true), 26, 0);
    }

    // Dung giao dien man hinh dang ky 2 cot va kiem tra hop le mo phong
    private void BuildRegister()
    {
        Header("Đăng ký tài khoản mới", "Tạo tài khoản để sử dụng hệ thống quản lý bệnh viện");
        _page.Block(new Stepper { Step = 1, BackColor = Color.White }, 66, 8);
        var heading = new CanvasPanel { BackColor = Color.White };
        var headingLabel = TextBlock("Thông tin cá nhân", 15, true);
        var sample = Link("Điền dữ liệu mẫu", FillRegistration); sample.TextAlign = ContentAlignment.MiddleRight;
        heading.Controls.Add(headingLabel); heading.Controls.Add(sample);
        heading.Resize += (_, _) => { headingLabel.SetBounds(0, 0, heading.Width - U(135), heading.Height); sample.SetBounds(heading.Width - U(135), 0, U(135), heading.Height); };
        _page.Block(heading, 30, 12);
        var grid = new FieldGrid { BackColor = Color.White };
        grid.Add(Field("name", "Họ và tên", "person", "Nhập họ và tên đầy đủ"));
        grid.Add(Field("employee", "Mã nhân viên", "badge", "Ví dụ: NV001"));
        grid.Add(Field("email", "Email nội bộ", "mail", "ten@hospital.vn"));
        grid.Add(Field("phone", "Số điện thoại", "phone", "Nhập số điện thoại"));
        grid.Add(Field("department", "Khoa", "building", "Chọn khoa", choices: ["Khoa Nội", "Khoa Ngoại", "Khoa Nhi", "Khoa Cấp cứu"]));
        grid.Add(Field("room", "Phòng", "building", "Chọn phòng", choices: ["Phòng khám 101", "Phòng khám 102", "Phòng điều dưỡng", "Phòng hành chính"]));
        grid.Add(Field("password", "Mật khẩu", "lock", "Nhập mật khẩu", true));
        grid.Add(Field("confirm", "Nhập lại mật khẩu", "lock", "Nhập lại mật khẩu", true));
        _page.Block(grid, grid.HeightFor, 0);
        Paragraph("Mật khẩu từ 8 ký tự, gồm chữ hoa, chữ thường, số và ký tự đặc biệt.", 9, color: Theme.Muted, gap: 8);
        var terms = new CheckBox { Text = "Tôi đã đọc và đồng ý với Chính sách bảo mật và Điều khoản sử dụng.", Font = Theme.Font(10), ForeColor = Theme.Navy, Checked = _terms, BackColor = Color.White };
        terms.CheckedChanged += (_, _) => _terms = terms.Checked; _page.Block(terms, width => width < 460 ? 52 : 36, 8); Status();
        var next = Button("Tiếp theo   →", () =>
        {
            var empty = grid.Fields.FirstOrDefault(f => f.Input.Editor is not null ? string.IsNullOrWhiteSpace(f.Input.Value) : f.Input.Combo!.SelectedIndex == 0);
            if (empty is not null) { empty.Input.Error = true; empty.Input.Invalidate(); if (empty.Input.Editor is not null) empty.Input.Editor.Focus(); else empty.Input.Combo!.Focus(); _status!.Text = "Vui lòng điền đầy đủ thông tin bắt buộc."; return; }
            if (!_terms) { _status!.Text = "Vui lòng xác nhận đồng ý với điều khoản sử dụng."; terms.Focus(); return; }
            string password = _values["password"];
            if (password.Length < 8 || !password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) || !password.Any(c => !char.IsLetterOrDigit(c)))
            { _status!.Text = "Mật khẩu cần đủ 8 ký tự, chữ hoa, chữ thường, số và ký tự đặc biệt."; grid.Fields[^2].Input.Editor!.Focus(); return; }
            if (_values["password"] != _values["confirm"]) { _status!.Text = "Mật khẩu nhập lại chưa khớp."; grid.Fields[^1].Input.Editor!.Focus(); return; }
            Navigate(Screen.RegisterOtp);
        });
        AcceptButton = next;
        _page.Block(Actions(Button("Quay lại", () => Navigate(Screen.Login), false), next), 48, 0);
    }
    // Dien nhanh du lieu mau vao form dang ky
    private void FillRegistration()
    {
        _values["name"] = "Nguyễn Văn A"; _values["employee"] = "NV001"; _values["email"] = "nguyenvana@hospital.vn";
        _values["phone"] = "0901234567"; _values["department"] = "Khoa Nội"; _values["room"] = "Phòng khám 101";
        _values["password"] = _values["confirm"] = "Hospital@2026"; _terms = true; Navigate(Screen.Register);
    }
    // An bot ky tu email khi hien thi thong bao gui OTP
    private static string Mask(string value)
    {
        int at = value.IndexOf('@'); return at > 0 ? value[..1] + new string('*', Math.Min(7, Math.Max(3, at - 1))) + value[at..] : "n*******@hospital.vn";
    }

    // Dung giao dien nhap ma OTP 6 chu so cho dang ky hoac dang nhap
    private void BuildOtp(bool registration)
    {
        if (!registration) _page.Block(new Illustration { Kind = "mail", BackColor = Color.White }, 76, 8);
        Header(registration ? "Đăng ký tài khoản mới" : "Xác thực danh tính", registration ? "Tạo tài khoản để sử dụng hệ thống quản lý bệnh viện" : "Nhập mã xác thực được gửi đến email nội bộ\nđể tiếp tục đăng nhập.");
        if (registration) { _page.Block(new Stepper { Step = 2, BackColor = Color.White }, 70, 12); Paragraph("Bước 2: Xác thực danh tính", 16, true, gap: 12); }
        var email = Mask(_values.GetValueOrDefault(registration ? "email" : "loginEmail", "nguyenvana@hospital.vn"));
        _page.Block(new Notice { Caption = "Mã xác thực được gửi đến " + email + "\nVui lòng kiểm tra hộp thư đến và thư rác.", BackColor = Color.White }, 76, 16);
        Paragraph("Nhập mã xác thực *", 11, true, gap: 12);
        _otp = new OtpInput { BackColor = Color.White }; _page.Block(_otp, 58, 12);
        var row = new CanvasPanel { BackColor = Color.White };
        _countdown = TextBlock("", 10, color: Theme.Muted);
        _resend = Button("Gửi lại mã", () => { _seconds = registration ? 120 : 300; _resendSeconds = 30; _status!.ForeColor = Theme.Blue; _status.Text = "Đã đặt lại bộ đếm trong bản xem trước."; UpdateCountdown(); }, false);
        _resend.Font = Theme.Font(9); row.Controls.Add(_countdown); row.Controls.Add(_resend);
        row.Resize += (_, _) => { int rw = U(160); _countdown.SetBounds(0, 0, Math.Max(20, row.Width - rw - U(12)), row.Height); _resend.SetBounds(row.Width - rw, 0, rw, row.Height); };
        _page.Block(row, 38, 12);
        if (registration) _page.Block(new Notice { Caption = "Không chia sẻ mã xác thực với bất kỳ ai.", Warning = true, BackColor = Color.White }, 48, 0);
        Status();
        var confirm = Button("Xác nhận", () =>
        {
            if (_seconds == 0) { _status!.Text = "Mã đã hết hạn. Vui lòng chọn Gửi lại mã."; return; }
            if (_otp.Value.Length != 6) { _status!.ForeColor = Color.FromArgb(186, 65, 65); _status.Text = "Vui lòng nhập đủ 6 chữ số. Bản xem trước chấp nhận mọi mã."; _otp.FocusFirst(); return; }
            if (registration) { _registeredAt = DateTime.Now; Navigate(Screen.Waiting); }
            else { _timer.Stop(); MessageBox.Show(this, "Đã hoàn tất luồng xem trước đăng nhập. Chưa thực hiện xác thực tài khoản thật.", "Bản xem trước", MessageBoxButtons.OK, MessageBoxIcon.Information); Navigate(Screen.Login); }
        });
        AcceptButton = confirm;
        if (registration) _page.Block(Actions(Button("Quay lại", () => Navigate(Screen.Register), false), confirm), 52, 0);
        else { _page.Block(confirm, 52, 16); Divider(); _page.Block(Link("Đổi tài khoản", () => Navigate(Screen.Login), true), 28, 0); }
        _seconds = registration ? 120 : 300; _resendSeconds = 30; UpdateCountdown(); _timer.Start();
    }
    // Cap nhat bo dem nguoc hieu luc OTP va thoi gian cho gui lai
    private void UpdateCountdown()
    {
        if (_countdown is not null) _countdown.Text = _seconds == 0 ? "Mã đã hết hạn · Vui lòng gửi lại" : $"Mã có hiệu lực trong {_seconds / 60:00}:{_seconds % 60:00}";
        if (_resend is not null) { _resend.Enabled = _resendSeconds == 0; _resend.Text = _resendSeconds == 0 ? "Gửi lại mã" : $"Gửi lại mã ({_resendSeconds:00}s)"; }
    }

    // Dung giao dien cho admin duyet sau khi dang ky xem thu
    private void BuildWaiting()
    {
        Paragraph("Đăng ký tài khoản", 18, true, true, gap: 12);
        _page.Block(new Stepper { Step = 3, BackColor = Color.White }, 66, 12);
        _page.Block(new Illustration { Kind = "document", BackColor = Color.White }, 76, 10);
        Paragraph("Đăng ký hoàn tất", 22, true, true, gap: 4);
        Paragraph("Yêu cầu đăng ký đã được ghi nhận\nvà đang chờ quản trị viên phê duyệt.", 11, center: true, color: Theme.Muted, gap: 22);
        var details = new PageStack { BackColor = Color.White };
        foreach (var item in new[] { ("Họ và tên", _values.GetValueOrDefault("name", "Nguyễn Văn A")), ("Email nội bộ", Mask(_values.GetValueOrDefault("email", "nguyenvana@hospital.vn"))), ("Thời gian đăng ký", (_registeredAt == default ? DateTime.Now : _registeredAt).ToString("dd/MM/yyyy HH:mm")), ("Trạng thái", "Đang chờ duyệt") })
        {
            var row = new CanvasPanel { BackColor = Color.White }; var caption = TextBlock(item.Item1, 10, color: Theme.Muted); var value = TextBlock(item.Item2, 10, true, color: item.Item1 == "Trạng thái" ? Color.FromArgb(170, 112, 0) : Theme.Navy);
            row.Controls.Add(caption); row.Controls.Add(value);
            row.Resize += (_, _) => { int cw = (int)(row.Width * .39); caption.SetBounds(0, 0, cw, row.Height); value.SetBounds(cw + U(12), 0, row.Width - cw - U(12), row.Height); };
            details.Block(row, 34, 0);
        }
        details.Resize += (_, _) => details.Arrange(details.Width);
        _page.Block(details, 136, 16);
        _page.Block(new Notice { Caption = "Bạn sẽ nhận thông báo qua email khi tài khoản được phê duyệt. Trong thời gian chờ, tài khoản chưa thể đăng nhập.", BackColor = Color.White }, width => width < 540 ? 88 : 68, 18);
        var home = Button("Về trang chủ", () => Navigate(Screen.Login)); AcceptButton = home; _page.Block(home, 52, 0);
    }
    // Cho phep nhan Esc de quay lai man hinh truoc
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _screen != Screen.Login) { Navigate(_screen == Screen.RegisterOtp ? Screen.Register : Screen.Login); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    protected override void Dispose(bool disposing) { if (disposing) { _timer.Dispose(); _reference?.Dispose(); } base.Dispose(disposing); }

    // Chup anh giao dien o nhieu kich thuoc cua so va kiem tra khong bi thanh cuon ngang
    internal void CapturePreviews(string directory)
    {
        Directory.CreateDirectory(directory);
        var report = new List<string>();
        ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Location = new Point(-20000, -20000);
        Show(); Application.DoEvents();
        foreach (var size in new[] { new Size(1152, 720), new Size(1536, 900), new Size(900, 640), new Size(760, 600) })
        {
            ClientSize = size;
            foreach (Screen screen in Enum.GetValues<Screen>())
            {
                Navigate(screen); ArrangeShell(); PerformLayout(); Application.DoEvents();
                if (_host.HorizontalScroll.Visible) throw new InvalidOperationException($"Unexpected horizontal scroll: {screen} {size}");
                if (_host.AutoScrollPosition != Point.Empty) throw new InvalidOperationException("Navigation must begin at the top of the page.");
                report.Add($"{screen} {size} DPI={DeviceDpi} host={_host.ClientSize} card={_card.Bounds} scroll={_host.AutoScrollPosition} display={_host.DisplayRectangle}");
                using var bitmap = new Bitmap(Width, Height); DrawToBitmap(bitmap, new Rectangle(Point.Empty, Size));
                bitmap.Save(Path.Combine(directory, $"{screen}-{size.Width}x{size.Height}.png"));
            }
        }
        _timer.Stop();
        File.WriteAllLines(Path.Combine(directory, "layout.txt"), report);
        ValidatePreviewFlow(directory);
        Hide();
    }

    // Tu dong kiem tra resize, an/hien mat khau, dan OTP va luong het han
    private void ValidatePreviewFlow(string directory)
    {
        var checks = new List<string>();
        void Check(bool condition, string description) { if (!condition) throw new InvalidOperationException(description); checks.Add("PASS: " + description); }
        ClientSize = new Size(1536, 900); _values.Clear(); Navigate(Screen.Login);
        ((Button)AcceptButton!).PerformClick();
        Check(_screen == Screen.Login && !string.IsNullOrWhiteSpace(_status!.Text), "Empty login shows an inline prompt.");
        FillRegistration(); var grid = _page.Controls.OfType<FieldGrid>().Single(); var field = grid.Fields[0];
        ClientSize = new Size(U(760), U(600)); ArrangeShell();
        Check(ReferenceEquals(grid, _page.Controls.OfType<FieldGrid>().Single()) && field.Input.Value == "Nguyễn Văn A", "Resize keeps controls, values and form state.");
        Check(grid.Fields[0].Left == grid.Fields[1].Left, "Narrow registration switches to one column.");
        ClientSize = new Size(U(1536), U(900)); ArrangeShell();
        Check(grid.Fields[0].Left != grid.Fields[1].Left && field.Input.Value == "Nguyễn Văn A", "Widening registration restores two columns and retains values.");
        var pass = grid.Fields[^2].Input;
        pass.Controls.OfType<Button>().Single().PerformClick(); Check(!pass.Editor!.UseSystemPasswordChar, "Password visibility can be toggled.");
        pass.Controls.OfType<Button>().Single().PerformClick(); Check(pass.Editor.UseSystemPasswordChar, "Password can be hidden again.");
        ((Button)AcceptButton!).PerformClick(); Check(_screen == Screen.RegisterOtp, "Sample registration moves to verification.");
        _otp!.PasteDigits("12 34-56"); Check(_otp.Value == "123456", "OTP paste distributes six digits and ignores separators.");
        var message = new Message(); ProcessCmdKey(ref message, Keys.Escape);
        Check(_screen == Screen.Register && _page.Controls.OfType<FieldGrid>().Single().Fields[0].Input.Value == "Nguyễn Văn A", "Escape returns to registration and retains data.");
        ((Button)AcceptButton!).PerformClick(); _otp!.PasteDigits("654321"); ((Button)AcceptButton!).PerformClick();
        Check(_screen == Screen.Waiting && _values["email"] == "nguyenvana@hospital.vn", "Preview verification moves to completion with the entered details.");
        Navigate(Screen.LoginOtp); _seconds = 0; _resendSeconds = 0; UpdateCountdown();
        Check(_resend!.Enabled && _countdown!.Text.Contains("hết hạn"), "Expired OTP presents the resend action.");
        _otp!.PasteDigits("123456"); ((Button)AcceptButton!).PerformClick();
        Check(_screen == Screen.LoginOtp && _status!.Text.Contains("hết hạn"), "Expired preview code cannot advance until the timer is reset.");
        File.WriteAllLines(Path.Combine(directory, "interaction-checks.txt"), checks); _timer.Stop();
    }
}
