namespace HospitalUsers.Forms;

public class AppForm : Form
{
    protected static readonly Color Navy = Color.FromArgb(13, 48, 88);
    protected static readonly Color Blue = Color.FromArgb(0, 105, 232);
    protected static readonly Color Muted = Color.FromArgb(86, 106, 131);
    protected static readonly Color Red = Color.FromArgb(177, 40, 52);
    protected readonly Panel Content;

    protected AppForm(string title)
    {
        Text = title + " | Quản lý người dùng";
        Name = GetType().Name;
        Font = new Font("Segoe UI", 10);
        ForeColor = Navy;
        BackColor = Color.FromArgb(239, 247, 255);
        ClientSize = new Size(1060, 690);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 245, BackColor = Navy };
        sidebar.Controls.Add(TextLabel("+", 25, 26, 180, 60, 38, Color.FromArgb(71, 221, 208), true));
        sidebar.Controls.Add(TextLabel("HỆ THỐNG\nQUẢN LÝ BỆNH VIỆN", 25, 108, 198, 82, 13, Color.White, true));
        sidebar.Controls.Add(TextLabel("Kết nối con người.\nNâng cao chất lượng chăm sóc.", 25, 205, 195, 74, 10, Color.FromArgb(182, 211, 239)));
        sidebar.Controls.Add(TextLabel("01  Hồ sơ nhân viên", 25, 310, 200, 32, 11, Color.White, true));
        sidebar.Controls.Add(TextLabel("Thông tin cá nhân và\nvai trò công tác.", 25, 348, 195, 56, 10, Color.FromArgb(182, 211, 239)));
        sidebar.Controls.Add(TextLabel("02  An toàn thông tin", 25, 430, 200, 32, 11, Color.White, true));
        sidebar.Controls.Add(TextLabel("Bảo vệ tài khoản bằng\nmật khẩu được băm có salt.", 25, 468, 195, 58, 10, Color.FromArgb(182, 211, 239)));
        sidebar.Controls.Add(TextLabel("NHÓM 1 • LẬP TRÌNH MẠNG\nBài tập 2.2", 25, 609, 198, 50, 9, Color.FromArgb(182, 211, 239)));
        Content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(28) };
        Controls.Add(Content);
        Controls.Add(sidebar);
    }

    protected static Label TextLabel(string text, int x, int y, int w, int h, float size = 10, Color? color = null, bool bold = false) =>
        new() { Text = text, Location = new Point(x, y), Size = new Size(w, h), AutoSize = false,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = color ?? Navy };

    protected static Button ActionButton(string text, string name, int x, int y, int width, bool primary = true) =>
        new() { Name = name, Text = text, Location = new Point(x, y), Size = new Size(width, 40),
            FlatStyle = FlatStyle.Flat, BackColor = primary ? Blue : Color.White,
            ForeColor = primary ? Color.White : Blue, Cursor = Cursors.Hand, UseVisualStyleBackColor = false };

    protected static Label ErrorLabel(int x, int y, int width, int height = 38) =>
        TextLabel("", x, y, width, height, 9, Red);

    protected static TextBox Input(string name, int x, int y, int width, int max, bool password = false) =>
        new() { Name = name, Location = new Point(x, y), Width = width, MaxLength = max,
            UseSystemPasswordChar = password, Font = new Font("Segoe UI", 11), BorderStyle = BorderStyle.FixedSingle };
}
