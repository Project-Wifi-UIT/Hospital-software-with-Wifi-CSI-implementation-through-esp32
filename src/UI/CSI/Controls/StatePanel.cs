namespace HospitalUsers.Forms.CsiControls;

// Vùng thông báo trạng thái dùng cho tải, trống, lỗi, từ chối và mất kết nối.
internal sealed class StatePanel : UserControl, ICsiWrap
{
    private readonly Font font = CsiDesign.Body();
    private readonly ScrollHostPanel scrollHost = new();
    private readonly TransparentFlowPanel content;
    private readonly ToneDot dot = new(14);
    private readonly Label message = new() { AutoSize = true, TabStop = false, Margin = Padding.Empty };
    private int wrapWidth;

    public StatePanel()
    {
        // Trạng thái ban đầu trước khi có layout; LayoutContent bật/tắt TabStop và
        // Selectable theo nhu cầu cuộn thực tế (R3).
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        BackColor = CsiDesign.Stage;
        DoubleBuffered = true;
        message.Font = font;
        message.ForeColor = CsiDesign.Navy;
        content = new TransparentFlowPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = false
        };
        content.Controls.Add(dot);
        content.Controls.Add(message);
        scrollHost.Controls.Add(content);
        Controls.Add(scrollHost);
        scrollHost.AccessibleName = "Vùng cuộn thông báo trạng thái";
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = "Thông báo trạng thái";
        Resize += (_, _) => LayoutContent();
        CsiDesign.OnDpiSettled(this, () => LayoutContent());
        SetStatus("Đang tải…", CsiTone.Neutral);
    }

    public void SetStatus(string text, CsiTone tone)
    {
        // R3: lặp lại đúng nội dung đang hiển thị phải giữ nguyên vị trí cuộn; chỉ khi
        // văn bản hoặc tông đổi mới đưa về đầu khung nhìn để thấy thông báo mới từ đầu.
        bool unchanged = message.Text == text && dot.Tone == tone;
        message.Text = text;
        message.ForeColor = CsiDesign.TextColor(tone);
        dot.Tone = tone;
        AccessibleDescription = text;
        LayoutContent(preserveScroll: unchanged);
    }

    public void SetWrapWidth(int deviceWidth)
    {
        wrapWidth = deviceWidth;
        LayoutContent();
    }

    private void LayoutContent(bool preserveScroll = false)
    {
        int width = ClientSize.Width;
        if (width <= 0) return;
        // Lề co giãn theo DPI nhưng không vượt quá nửa chiều rộng thực tế. wrapWidth do máy chủ
        // đặt có thể đã cũ hoặc lớn hơn panel nên luôn bị chặn bởi chiều rộng client hiện tại;
        // các mức tối thiểu cố định gây tràn được bỏ để nội dung luôn nằm trong panel.
        int margin = Math.Min(LogicalToDeviceUnits(24), width / 2);
        int clientAvailable = Math.Max(1, width - margin * 2);
        int available = wrapWidth > 0 ? Math.Min(wrapWidth, clientAvailable) : clientAvailable;
        Size dotSize = dot.GetPreferredSize(Size.Empty);
        int textWidth = Math.Max(1,
            available - dotSize.Width - dot.Margin.Horizontal - LogicalToDeviceUnits(8));
        message.MaximumSize = new Size(textWidth, 0);
        Size preferred = content.GetPreferredSize(new Size(available, 0));
        preferred.Width = Math.Min(preferred.Width, available);
        int x = Math.Max(margin, (width - preferred.Width) / 2);
        int y = Math.Max(margin, (ClientSize.Height - preferred.Height) / 2);
        // R2: khung cuộn luôn khớp khung nhìn và nội dung luôn đặt tuyệt đối từ đầu
        // khung nhìn; khi thông báo cao hơn panel, scrollHost hiện thanh cuộn dọc để
        // dòng cuối vẫn tới được thay vì tràn ra ngoài và bị cắt mất.
        Point savedScroll = scrollHost.AutoScrollPosition;
        if (scrollHost.IsHandleCreated) scrollHost.AutoScrollPosition = Point.Empty;
        scrollHost.Bounds = ClientRectangle;
        content.Bounds = new Rectangle(x, y, preferred.Width, preferred.Height);
        scrollHost.PerformLayout();
        // R3: nội dung không đổi thì trả lại vị trí cuộn cũ; setter tự kẹp vào khoảng
        // hợp lệ nên nội dung ngắn hơn cũng không bị cuộn quá biên.
        if (preserveScroll && scrollHost.IsHandleCreated)
            scrollHost.AutoScrollPosition = new Point(-savedScroll.X, -savedScroll.Y);
        // Vùng cuộn chỉ nhận focus bàn phím khi thật sự cần cuộn, tránh điểm dừng Tab thừa.
        // R3: walk Tab của cha coi UserControl là MỘT điểm dừng và không đi sâu vào bên
        // trong nó, nên chính StatePanel phải chọn được khi nội dung tràn; focus sau đó
        // được ContainerControl chuyển tiếp xuống scrollHost (con duy nhất chọn được).
        bool overflow = (y + preferred.Height) > ClientSize.Height;
        scrollHost.SetKeyboardFocusable(overflow);
        TabStop = overflow;
        SetStyle(ControlStyles.Selectable, overflow);
    }

    // Panel cuộn dọc chứa nội dung thông báo: khi văn bản gói lại cao hơn khung nhìn,
    // thanh cuộn dọc xuất hiện để toàn bộ thông báo vẫn tới được. R3: vùng cuộn bật
    // Selectable nên nhận được focus bàn phím khi TabStop bật, cuộn được bằng phím mũi
    // tên, Home/End/PageUp/PageDown và vẽ khung focus nhìn thấy được.
    private sealed class ScrollHostPanel : Panel
    {
        private const int WM_KEYDOWN = 0x0100;
        private bool focusCueVisible;

        public ScrollHostPanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            // R3: Panel mặc định Selectable=false khiến CanSelect luôn false, TabStop
            // không có tác dụng và SelectNextControl bỏ qua. Selectable được bật/tắt
            // theo nhu cầu cuộn qua KeyboardFocusable do StatePanel quyết định.
            BackColor = Color.Transparent;
            AutoScroll = true;
            TabStop = false;
            Margin = Padding.Empty;
            Padding = Padding.Empty;
        }

        // R3: bật/tắt khả năng nhận focus bàn phím (TabStop + Selectable) theo nhu cầu
        // cuộn; khi nội dung vừa khung nhìn vùng cuộn không tạo điểm dừng thừa nào.
        internal void SetKeyboardFocusable(bool value)
        {
            TabStop = value;
            SetStyle(ControlStyles.Selectable, value);
        }

        // Bước cuộn một dòng quy đổi theo DPI; bước trang bằng chiều cao khung nhìn.
        private int LineStep => Math.Max(1, LogicalToDeviceUnits(16));
        private int PageStep => Math.Max(1, ClientSize.Height);

        // Vị trí cuộn dọc hiện tại tính bằng pixel từ đầu nội dung (dương = cuộn xuống).
        private int CurrentScrollY => -AutoScrollPosition.Y;

        // True khi nội dung cao hơn khung nhìn, tức là thật sự có gì đó để cuộn.
        private bool CanScroll => DisplayRectangle.Height > ClientSize.Height;

        // R3: xử lý phím cuộn trong ProcessCmdKey, trước khi phím biến thành sự kiện
        // KeyDown. ProcessCmdKey chỉ chạy trên điều khiển đang có focus nên không cần
        // tự kiểm tra Focused; phím không liên quan (Tab, ký tự...) được chuyển tiếp
        // cho xử lý mặc định của cha.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (msg.Msg == WM_KEYDOWN && CanScroll)
            {
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Up:       ScrollBy(-LineStep);               return true;
                    case Keys.Down:     ScrollBy(LineStep);                return true;
                    case Keys.PageUp:   ScrollBy(-PageStep);               return true;
                    case Keys.PageDown: ScrollBy(PageStep);                return true;
                    case Keys.Home:     ScrollTo(0);                       return true;
                    case Keys.End:      ScrollTo(DisplayRectangle.Height); return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // AutoScrollPosition nhận giá trị dương để cuộn xuống và tự kẹp vào khoảng hợp lệ.
        private void ScrollBy(int delta) => ScrollTo(CurrentScrollY + delta);

        private void ScrollTo(int y) => AutoScrollPosition = new Point(0, Math.Max(0, y));

        protected override void OnGotFocus(EventArgs e)
        {
            focusCueVisible = true;
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            focusCueVisible = false;
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (focusCueVisible) DrawFocusCue(e.Graphics);
        }

        // R3: khung focus dày 2 px logic màu xanh design-system, vẽ trọn trong biên
        // điều khiển. Tách thành phương thức riêng để kiểm thử offscreen render trực
        // tiếp lên bitmap.
        internal void DrawFocusCue(Graphics g)
        {
            int thickness = Math.Max(2, LogicalToDeviceUnits(2));
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            if (width <= 0 || height <= 0) return;
            using var brush = new SolidBrush(CsiDesign.Blue);
            g.FillRectangle(brush, 0, 0, width, thickness);
            g.FillRectangle(brush, 0, height - thickness, width, thickness);
            g.FillRectangle(brush, 0, 0, thickness, height);
            g.FillRectangle(brush, width - thickness, 0, thickness, height);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) font.Dispose();
        base.Dispose(disposing);
    }
}
